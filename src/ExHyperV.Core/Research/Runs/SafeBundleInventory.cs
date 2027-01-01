using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using ExHyperV.Tools;

namespace ExHyperV.Research;

internal sealed class SafeBundleInventory
{
    internal const string UnsafeLinkCode = "bundle.unsafeLink";

    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase
        : StringComparison.Ordinal;

    private readonly string root;
    private readonly string prefix;
    private readonly IResearchPathProbe probe;
    private readonly CancellationToken cancellationToken;
    private readonly Func<string, IEnumerable<string>> enumerate;

    internal SafeBundleInventory(string root, CancellationToken cancellationToken,
        IResearchPathProbe? probe = null, Func<string, IEnumerable<string>>? enumerate = null)
    {
        this.root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        prefix = DirectoryPrefix(this.root);
        this.probe = probe ?? ResearchPathProbe.Instance;
        this.enumerate = enumerate ?? EnumerateChildren;
        this.cancellationToken = cancellationToken;
    }

    internal FileAttributes? Inspect(string path)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(path, Path.GetFullPath(path), StringComparison.Ordinal) ||
            (!string.Equals(path, root, PathComparison) && !IsUnder(path, prefix)))
            throw new IOException("The selected path is outside the evidence bundle.");
        return ResearchPathProbe.Inspect(probe, path);
    }

    internal bool IsFile(string path) =>
        Inspect(path) is FileAttributes attrs && (attrs & FileAttributes.Directory) == 0;

    internal void RequireFile(string path)
    {
        if (!IsFile(path)) throw new FileNotFoundException("The selected bundle entry is no longer a file.", path);
    }

    internal List<string> ReadFiles()
    {
        List<string> files = [];
        Stack<string> directories = new();
        directories.Push(root);
        while (directories.TryPop(out string? dir))
        {
            if (Inspect(dir) is not FileAttributes directory || (directory & FileAttributes.Directory) == 0)
                throw new DirectoryNotFoundException("The selected bundle directory is unavailable.");

            foreach (string entry in enumerate(dir))
            {
                if (Inspect(entry) is not FileAttributes attributes)
                    throw new FileNotFoundException("An enumerated bundle entry disappeared.", entry);
                if ((attributes & FileAttributes.Directory) != 0)
                    directories.Push(entry);
                else
                    files.Add(entry);
            }
        }
        return files;
    }

    internal static string AdapterPrefix(string root, string adapterId)
    {
        if (adapterId.Contains('/') || adapterId.Contains('\\') || !ResearchEvidenceVerifier.IsPortableFileName(adapterId))
            throw new IOException("The adapter identifier is not a valid bundle directory name.");
        return DirectoryPrefix(Path.Combine(root, "artifacts", adapterId));
    }

    internal static bool IsWriting(string path) =>
        path.EndsWith(ResearchEvidenceBundleWriter.WritingSuffix, PathComparison);

    internal static bool IsUnder(string path, string directoryPrefix) =>
        path.Length > directoryPrefix.Length && path.StartsWith(directoryPrefix, PathComparison);

    private static string DirectoryPrefix(string path) =>
        Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;

    private static IEnumerable<string> EnumerateChildren(string path) =>
        // Yield links so Inspect can report them. Recursion stays explicit and
        // only occurs after checking the node and all of its ancestors.
        Directory.EnumerateFileSystemEntries(path, "*", new EnumerationOptions
        {
            RecurseSubdirectories = false,
            AttributesToSkip = 0,
            IgnoreInaccessible = false,
        });
}
