using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace ExHyperV.Research;

/// <summary>
/// R-03 prototype — handle-based bundle walker.
///
/// Purpose: evaluate whether opening each walked entry with
/// FILE_FLAG_OPEN_REPARSE_POINT and inspecting its attribute tag
/// info on the returned handle closes the TOCTOU window that
/// path-based <see cref="SafeBundleInventory"/> cannot close.
///
/// This file is intentionally internal and prototype-shaped. It is
/// NOT wired into any production call site. Its only consumers are
/// race-regression tests in <c>ResearchTocttouPrototypeTests</c>.
/// If the prototype qualifies, the plan in
/// <c>investigations/R-03-tocttou-design.md</c> becomes the
/// migration path; if it does not, the alternatives in §6 of that
/// doc are the next step.
/// </summary>
internal static partial class HandleBasedBundleWalker
{
    private const uint FILE_GENERIC_READ = 0x80000000; // GENERIC_READ for CreateFileW
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_FLAG_BACKUP_SEMANTICS = 0x02000000;
    private const uint FILE_FLAG_OPEN_REPARSE_POINT = 0x00200000;
    private const uint FILE_ATTRIBUTE_REPARSE_POINT = 0x00000400;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    private const int FileAttributeTagInfoClass = 9;
    private const int FileIdInfoClass = 18;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial SafeFileHandle CreateFileW(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleEx(
        SafeFileHandle hFile, int fileInformationClass, out FileAttributeTagInfo info, uint dwBufferSize);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("kernel32.dll", EntryPoint = "GetFileInformationByHandleEx", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandleExIdInfo(
        SafeFileHandle hFile, int fileInformationClass, out FileIdInfo info, uint dwBufferSize);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }

    /// <summary>
    /// Result of walking a single entry. The walker inspects each entry
    /// through its validated handle and classifies it; it does not itself
    /// hash content. <see cref="AllowedForHashing"/> is the verdict a
    /// production caller would use as the authorization gate before
    /// opening the entry for its own read-and-hash step.
    /// </summary>
    internal enum EntryVerdict
    {
        /// <summary>
        /// Handle-based inspection found no reparse point and the
        /// bundle-root identity has not changed. A caller may now open
        /// the entry's content for hashing. The walker itself did NOT
        /// hash — the name reflects the authorization, not a completed
        /// hash operation.
        /// </summary>
        AllowedForHashing,
        RefusedReparsePoint,
        RefusedAncestorSwapped,
        RefusedOpenFailed,
    }

    internal readonly record struct EntryResult(string Path, EntryVerdict Verdict);

    /// <summary>
    /// Walks <paramref name="bundleRoot"/> with handle-based no-follow
    /// containment. Each entry is opened with
    /// FILE_FLAG_OPEN_REPARSE_POINT and checked on the returned handle.
    /// Ancestor identity is pinned by capturing the root's
    /// (volume, file-id) at start and re-verifying before each entry read.
    ///
    /// The <paramref name="beforeEntryOpen"/> callback is a deterministic
    /// race-test hook: tests inject a mutator here to swap files between
    /// enumeration and open. In production code this parameter is null
    /// and the hook is a no-op.
    /// </summary>
    internal static async Task<IReadOnlyList<EntryResult>> WalkAsync(
        string bundleRoot,
        Func<string, Task>? beforeEntryOpen,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        using SafeFileHandle rootHandle = OpenNoFollow(bundleRoot);
        FileAttributeTagInfo rootAttrs = ReadAttributeTag(rootHandle);
        if ((rootAttrs.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
        {
            return [new EntryResult(bundleRoot, EntryVerdict.RefusedReparsePoint)];
        }

        FileIdInfo rootId = ReadIdInfo(rootHandle);

        List<EntryResult> results = [];

        // Enumerate via path for now — the TOCTOU window the prototype
        // closes is at the per-entry open, not at enumeration. Ancestor
        // identity is the separate check below.
        foreach (string entry in Directory.EnumerateFileSystemEntries(bundleRoot, "*",
            SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Deterministic race hook: let a test mutate the entry here.
            if (beforeEntryOpen is not null)
                await beforeEntryOpen(entry).ConfigureAwait(false);

            // Ancestor-swap check: has the bundle root's identity changed
            // since we captured it? If so, the whole walk is suspect.
            try
            {
                using SafeFileHandle currentRoot = OpenNoFollow(bundleRoot);
                FileIdInfo currentRootId = ReadIdInfo(currentRoot);
                if (currentRootId.VolumeSerialNumber != rootId.VolumeSerialNumber
                    || currentRootId.FileIdLow != rootId.FileIdLow
                    || currentRootId.FileIdHigh != rootId.FileIdHigh)
                {
                    results.Add(new EntryResult(entry, EntryVerdict.RefusedAncestorSwapped));
                    continue;
                }
            }
            catch (Win32Exception)
            {
                results.Add(new EntryResult(entry, EntryVerdict.RefusedAncestorSwapped));
                continue;
            }

            SafeFileHandle? entryHandle = null;
            try
            {
                entryHandle = OpenNoFollow(entry);
                FileAttributeTagInfo entryAttrs = ReadAttributeTag(entryHandle);
                if ((entryAttrs.FileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0)
                {
                    results.Add(new EntryResult(entry, EntryVerdict.RefusedReparsePoint));
                }
                else
                {
                    results.Add(new EntryResult(entry, EntryVerdict.AllowedForHashing));
                }
            }
            catch (Win32Exception)
            {
                results.Add(new EntryResult(entry, EntryVerdict.RefusedOpenFailed));
            }
            finally
            {
                entryHandle?.Dispose();
            }
        }

        return results;
    }

    private static SafeFileHandle OpenNoFollow(string path)
    {
        // FILE_FLAG_BACKUP_SEMANTICS lets us open either a directory or a
        // file handle through CreateFileW; combined with
        // FILE_FLAG_OPEN_REPARSE_POINT it returns a handle on the link
        // itself, not its target. The handle is then inspected with
        // GetFileInformationByHandleEx — the caller does not need to
        // know file-vs-directory in advance.
        uint flags = FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT;
        SafeFileHandle handle = CreateFileW(
            path,
            FILE_GENERIC_READ,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            IntPtr.Zero,
            OPEN_EXISTING,
            flags,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(err);
        }
        return handle;
    }

    private static FileAttributeTagInfo ReadAttributeTag(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass,
            out FileAttributeTagInfo info, (uint)Marshal.SizeOf<FileAttributeTagInfo>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return info;
    }

    private static FileIdInfo ReadIdInfo(SafeFileHandle handle)
    {
        if (!GetFileInformationByHandleExIdInfo(handle, FileIdInfoClass,
            out FileIdInfo info, (uint)Marshal.SizeOf<FileIdInfo>()))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return info;
    }
}
