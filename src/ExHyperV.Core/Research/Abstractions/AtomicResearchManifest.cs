using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ExHyperV.Research;

internal static class AtomicResearchManifest
{
    internal static async Task PublishAsync<T>(string path, T value, IResearchPathProbe pathProbe,
        Func<Stream, T, CancellationToken, Task> serialize, CancellationToken cancellationToken, bool overwrite = true)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string directory = Path.GetDirectoryName(path)!;
        string staging = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.writing");
        ResearchPathProbe.Inspect(pathProbe, path);
        Directory.CreateDirectory(directory);
        ResearchPathProbe.Inspect(pathProbe, staging);
        bool ownsStaging = false;
        try
        {
            await using (FileStream stream = new(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
            {
                ownsStaging = true;
                await serialize(stream, value, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            ResearchPathProbe.Inspect(pathProbe, staging);
            ResearchPathProbe.Inspect(pathProbe, path);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(staging, path, overwrite);
            ownsStaging = false;
        }
        finally
        {
            if (ownsStaging)
            {
                try
                {
                    if (ResearchPathProbe.Inspect(pathProbe, staging) is not null) File.Delete(staging);
                }
                catch (IOException) { /* Keep the original publication failure. */ }
                catch (UnauthorizedAccessException) { /* Keep the original publication failure. */ }
            }
        }
    }
}
