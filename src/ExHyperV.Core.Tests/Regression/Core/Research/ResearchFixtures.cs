using System;
using System.Collections.Immutable;
using System.IO;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// Reproducible, owned fixtures for the Research tier.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="WriteTinyPe"/> emits a minimal managed PE32 using BCL's
/// <see cref="ManagedPEBuilder"/>. This is PE byte assembly from
/// <c>System.Reflection.Metadata</c>, <b>not</b> compilation — no C#
/// compiler is loaded, and the call is trim-safe. The output is ~1 KiB.
/// The same input deterministically produces the same bytes, so the
/// fixture is reproducible without a checked-in binary.
/// </para>
/// <para>
/// If a caller needs a non-PE file to assert the adapter's isPe=false
/// path, <see cref="WriteNonPe"/> writes a tiny text file instead.
/// </para>
/// </remarks>
internal static class ResearchFixtures
{
    public static string WriteTinyPe(string path)
    {
        MetadataBuilder metadata = new();
        metadata.AddModule(
            generation: 0,
            moduleName: metadata.GetOrAddString("TinyPe.exe"),
            mvid: metadata.GetOrAddGuid(Guid.NewGuid()),
            encId: default,
            encBaseId: default);
        metadata.AddAssembly(
            name: metadata.GetOrAddString("TinyPe"),
            version: new Version(1, 0, 0, 0),
            culture: default,
            publicKey: default,
            flags: 0,
            hashAlgorithm: AssemblyHashAlgorithm.None);

        BlobBuilder ilStream = new();
        BlobBuilder mappedFieldData = new();
        ManagedPEBuilder peBuilder = new(
            header: PEHeaderBuilder.CreateExecutableHeader(),
            metadataRootBuilder: new MetadataRootBuilder(metadata),
            ilStream: ilStream,
            mappedFieldData: mappedFieldData,
            flags: CorFlags.ILOnly);

        BlobBuilder peBytes = new();
        peBuilder.Serialize(peBytes);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None);
        peBytes.WriteContentTo(fs);
        return path;
    }

    public static string WriteNonPe(string path, string content = "owned fixture — not a PE.\n")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    public static string WriteZeroBytes(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using FileStream fs = new(path, FileMode.Create, FileAccess.Write, FileShare.None);
        _ = fs;
        return path;
    }
}
