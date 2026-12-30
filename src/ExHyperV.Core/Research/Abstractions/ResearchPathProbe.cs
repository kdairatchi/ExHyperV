using System.IO;
using ExHyperV.Tools;

namespace ExHyperV.Research;

internal interface IResearchPathProbe
{
    FileAttributes? ReadAttributes(string path);
}

internal sealed class ResearchPathProbe : IResearchPathProbe
{
    internal static readonly ResearchPathProbe Instance = new();

    public FileAttributes? ReadAttributes(string path)
    {
        try { return File.GetAttributes(path); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    internal static FileAttributes? Inspect(IResearchPathProbe probe, string fullPath)
    {
        string root = Path.GetPathRoot(fullPath)!;
        bool uncShare = root.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ||
                        (root.StartsWith(@"\\", StringComparison.Ordinal) &&
                         !root.StartsWith(@"\\?\", StringComparison.Ordinal) &&
                         !root.StartsWith(@"\\.\", StringComparison.Ordinal));
        Stack<string> components = new();
        for (string? path = fullPath; path is not null; path = Path.GetDirectoryName(path))
        {
            // Windows supports attributes on paths inside a share but not on the share itself.
            if (uncShare && string.Equals(Path.TrimEndingDirectorySeparator(path),
                    Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase))
                break;
            components.Push(path);
        }

        FileAttributes? attributes = uncShare ? FileAttributes.Directory : null;
        foreach (string component in components)
        {
            attributes = probe.ReadAttributes(component);
            if (attributes is null)
                return null;
            if ((attributes.Value & FileAttributes.ReparsePoint) != 0)
                throw ReparsePointSafety.ReparseRejected(component);
        }
        return attributes;
    }
}
