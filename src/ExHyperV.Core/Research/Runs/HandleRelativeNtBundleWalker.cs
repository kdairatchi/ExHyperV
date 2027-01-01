using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ExHyperV.Research;

/// <summary>
/// R-03 Option B — bounded feasibility prototype for handle-relative
/// bundle inspection via <c>NtCreateFile</c> with <c>RootDirectory</c>.
///
/// Purpose: evaluate whether a TRULY handle-relative open closes the
/// intermediate-ancestor boundary that <see cref="HandleBasedBundleWalker"/>
/// cannot close (it still resolves every open via a full path). The
/// Win32 <c>CreateFileW</c> surface has no handle-relative form; the
/// supported path is <c>NtCreateFile</c> in <c>ntdll.dll</c>, which
/// takes <c>OBJECT_ATTRIBUTES.RootDirectory</c> — a parent directory
/// handle the kernel resolves the child name against.
///
/// This file is intentionally internal and prototype-shaped, consumed
/// only by <c>ResearchHandleRelativeNtPrototypeTests</c>. It is NOT
/// wired into any production call site. Its narrow surface is
/// <see cref="OpenChild"/>: open one single-component child name
/// against a parent handle. Enumeration and recursion are explicitly
/// out of scope for this prototype; what is demonstrated here is the
/// one primitive on which an enumeration loop could be built.
/// </summary>
internal static partial class HandleRelativeNtBundleWalker
{
    // Access masks for NtCreateFile (as GENERIC_* mapped via STANDARD_RIGHTS + type-specific).
    private const uint GENERIC_READ = 0x80000000;
    private const uint SYNCHRONIZE = 0x00100000;
    private const uint FILE_LIST_DIRECTORY = 0x00000001;
    private const uint FILE_TRAVERSE = 0x00000020;

    // Share access.
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint FILE_SHARE_DELETE = 0x00000004;

    // CreateDisposition.
    private const uint FILE_OPEN = 0x00000001;

    // CreateOptions.
    private const uint FILE_DIRECTORY_FILE = 0x00000001;
    private const uint FILE_SYNCHRONOUS_IO_NONALERT = 0x00000020;
    private const uint FILE_NON_DIRECTORY_FILE = 0x00000040;
    private const uint FILE_OPEN_REPARSE_POINT = 0x00200000;

    // OBJECT_ATTRIBUTES.Attributes.
    private const uint OBJ_CASE_INSENSITIVE = 0x00000040;

    // Status codes of interest.
    private const int STATUS_SUCCESS = 0;
    private const int STATUS_REPARSE = unchecked((int)0x00000104);
    private const int STATUS_IO_REPARSE_TAG_NOT_HANDLED = unchecked((int)0xC0000279);
    private const int STATUS_OBJECT_PATH_SYNTAX_BAD = unchecked((int)0xC000003B);

    [StructLayout(LayoutKind.Sequential)]
    private struct UNICODE_STRING
    {
        public ushort Length;
        public ushort MaximumLength;
        public IntPtr Buffer;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OBJECT_ATTRIBUTES
    {
        public uint Length;
        public IntPtr RootDirectory;
        public IntPtr ObjectName;
        public uint Attributes;
        public IntPtr SecurityDescriptor;
        public IntPtr SecurityQualityOfService;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_STATUS_BLOCK
    {
        public IntPtr Status;
        public IntPtr Information;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [LibraryImport("ntdll.dll", EntryPoint = "NtCreateFile")]
    private static partial int NtCreateFile(
        out IntPtr FileHandle,
        uint DesiredAccess,
        ref OBJECT_ATTRIBUTES ObjectAttributes,
        out IO_STATUS_BLOCK IoStatusBlock,
        IntPtr AllocationSize,
        uint FileAttributes,
        uint ShareAccess,
        uint CreateDisposition,
        uint CreateOptions,
        IntPtr EaBuffer,
        uint EaLength);

    /// <summary>
    /// Verdict of a single handle-relative open attempt.
    /// </summary>
    internal enum OpenVerdict
    {
        /// <summary>The kernel resolved the child name against the parent handle and opened it. Caller holds a validated handle.</summary>
        OpenedHandleRelatively,
        /// <summary>The child is a reparse point and the prototype refuses to follow it.</summary>
        RefusedReparsePoint,
        /// <summary>The child name contains a path separator — enforce single-component names only.</summary>
        RefusedNonSingleComponent,
        /// <summary>NtCreateFile returned a non-success status for a reason other than reparse.</summary>
        OpenFailed,
    }

    internal readonly record struct OpenResult(OpenVerdict Verdict, SafeFileHandle? Handle, int NtStatus)
    {
        public bool Success => Verdict == OpenVerdict.OpenedHandleRelatively && Handle is { IsInvalid: false };
    }

    /// <summary>
    /// Open a directory given its absolute path, in a way that lets it
    /// serve as a parent handle for subsequent <see cref="OpenChild"/>
    /// calls. Opens with <c>FILE_LIST_DIRECTORY</c>, <c>FILE_TRAVERSE</c>,
    /// and <c>SYNCHRONIZE</c>, disallowing reparse-point follow.
    /// </summary>
    internal static SafeFileHandle OpenDirectoryByPath(string absolutePath)
    {
        if (!Path.IsPathRooted(absolutePath))
            throw new ArgumentException("Absolute path is required.", nameof(absolutePath));

        string ntName = @"\??\" + absolutePath;
        using UnicodeStringBuffer nameBuffer = new(ntName);
        OBJECT_ATTRIBUTES objAttr = default;
        objAttr.Length = (uint)Marshal.SizeOf<OBJECT_ATTRIBUTES>();
        objAttr.RootDirectory = IntPtr.Zero;
        objAttr.ObjectName = nameBuffer.AsPointer(out UNICODE_STRING _);
        objAttr.Attributes = OBJ_CASE_INSENSITIVE;

        int status = NtCreateFile(
            out IntPtr handle,
            FILE_LIST_DIRECTORY | FILE_TRAVERSE | SYNCHRONIZE,
            ref objAttr,
            out _,
            IntPtr.Zero,
            FileAttributes: 0,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            FILE_OPEN,
            FILE_DIRECTORY_FILE | FILE_SYNCHRONOUS_IO_NONALERT | FILE_OPEN_REPARSE_POINT,
            IntPtr.Zero,
            EaLength: 0);

        if (status != STATUS_SUCCESS)
            throw new Win32Exception(status, $"NtCreateFile for '{absolutePath}' returned 0x{status:X8}.");

        return new SafeFileHandle(handle, ownsHandle: true);
    }

    /// <summary>
    /// Open <paramref name="childName"/> (a single path component, NOT a
    /// nested path like <c>sub\\leaf</c>) relative to <paramref name="parent"/>.
    /// The kernel resolves the name against the parent handle's inode,
    /// which is what closes the intermediate-ancestor boundary: a rename
    /// at any level above <paramref name="parent"/> is invisible to this
    /// call, because the call never looks at those levels.
    /// </summary>
    internal static OpenResult OpenChild(SafeFileHandle parent, string childName, bool asDirectory)
    {
        if (parent is null || parent.IsInvalid)
            throw new ArgumentException("Parent handle must be a valid open directory handle.", nameof(parent));
        if (string.IsNullOrEmpty(childName))
            throw new ArgumentException("Child name is required.", nameof(childName));
        if (childName.Contains('\\') || childName.Contains('/'))
            return new OpenResult(OpenVerdict.RefusedNonSingleComponent, Handle: null, NtStatus: 0);

        using UnicodeStringBuffer nameBuffer = new(childName);
        OBJECT_ATTRIBUTES objAttr = default;
        objAttr.Length = (uint)Marshal.SizeOf<OBJECT_ATTRIBUTES>();
        objAttr.RootDirectory = parent.DangerousGetHandle();
        objAttr.ObjectName = nameBuffer.AsPointer(out UNICODE_STRING _);
        objAttr.Attributes = OBJ_CASE_INSENSITIVE;

        uint access = asDirectory
            ? (FILE_LIST_DIRECTORY | FILE_TRAVERSE | SYNCHRONIZE)
            : (GENERIC_READ | SYNCHRONIZE);
        uint createOptions = (asDirectory ? FILE_DIRECTORY_FILE : FILE_NON_DIRECTORY_FILE)
            | FILE_SYNCHRONOUS_IO_NONALERT | FILE_OPEN_REPARSE_POINT;

        int status = NtCreateFile(
            out IntPtr handle,
            access,
            ref objAttr,
            out _,
            IntPtr.Zero,
            FileAttributes: 0,
            FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            FILE_OPEN,
            createOptions,
            IntPtr.Zero,
            EaLength: 0);

        if (status == STATUS_IO_REPARSE_TAG_NOT_HANDLED || status == STATUS_REPARSE)
            return new OpenResult(OpenVerdict.RefusedReparsePoint, Handle: null, NtStatus: status);
        if (status != STATUS_SUCCESS)
            return new OpenResult(OpenVerdict.OpenFailed, Handle: null, NtStatus: status);

        return new OpenResult(OpenVerdict.OpenedHandleRelatively,
            Handle: new SafeFileHandle(handle, ownsHandle: true),
            NtStatus: STATUS_SUCCESS);
    }

    /// <summary>
    /// Unmanaged buffer holding a <c>UNICODE_STRING</c> plus its WCHAR
    /// backing store. The struct's <c>Buffer</c> field points into the
    /// same allocation so a single free releases both.
    /// </summary>
    private sealed class UnicodeStringBuffer : IDisposable
    {
        private IntPtr allocation;
        private ushort byteLength;

        internal UnicodeStringBuffer(string value)
        {
            byte[] bytes = Encoding.Unicode.GetBytes(value);
            if (bytes.Length > ushort.MaxValue)
                throw new ArgumentException("UNICODE_STRING buffer exceeds 64 KiB.", nameof(value));
            byteLength = (ushort)bytes.Length;

            int totalSize = Marshal.SizeOf<UNICODE_STRING>() + bytes.Length;
            allocation = Marshal.AllocHGlobal(totalSize);
            IntPtr wcharStart = IntPtr.Add(allocation, Marshal.SizeOf<UNICODE_STRING>());
            Marshal.Copy(bytes, 0, wcharStart, bytes.Length);

            UNICODE_STRING us = new()
            {
                Length = byteLength,
                MaximumLength = byteLength,
                Buffer = wcharStart,
            };
            Marshal.StructureToPtr(us, allocation, fDeleteOld: false);
        }

        internal IntPtr AsPointer(out UNICODE_STRING readBack)
        {
            readBack = Marshal.PtrToStructure<UNICODE_STRING>(allocation);
            return allocation;
        }

        public void Dispose()
        {
            if (allocation != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(allocation);
                allocation = IntPtr.Zero;
            }
        }
    }
}
