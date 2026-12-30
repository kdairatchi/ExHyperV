using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchCompletionStore : IResearchCompletionStore
{
    /// <summary>File name of the persisted completion record, under the run's evidence root.</summary>
    public const string CompletionFileName = "completion.json";

    private const string WritingSuffix = ".writing";

    private readonly ResearchSettings settings;
    private readonly IResearchPathProbe pathProbe;

    /// <summary>Creates a store rooted at <paramref name="settings"/>'s configured evidence path.</summary>
    public ResearchCompletionStore(ResearchSettings settings)
        : this(settings, ResearchPathProbe.Instance) { }

    internal ResearchCompletionStore(ResearchSettings settings, IResearchPathProbe pathProbe)
    {
        this.pathProbe = pathProbe;
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <inheritdoc />
    public async Task<ApiResponse> SaveAsync(string runId, ResearchRunCompletion completion, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);
        ArgumentNullException.ThrowIfNull(completion);
        // Identity binding for the completion payload: refuse to persist
        // a record whose embedded RunId disagrees with the owned folder's
        // canonical id. Without this, a caller could write run A's
        // completion into run B's folder.
        if (!string.Equals(completion.RunId, resolved.Data.CanonicalId, StringComparison.Ordinal))
            return ApiResponse.Fail(
                ResearchIdentity.IdentityMismatchError("completion", resolved.Data.CanonicalId),
                kind: ApiErrorKind.InvalidArgument);

        string dir = resolved.Data.OwnedFolder;
        string finalPath = Path.Combine(dir, CompletionFileName);
        string writingPath = finalPath + WritingSuffix;

        try
        {
            ResearchPathProbe.Inspect(pathProbe, finalPath);
            ResearchPathProbe.Inspect(pathProbe, writingPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse.Fail("completion.store.accessDenied: could not safely access the completion record.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }

        try
        {
            Directory.CreateDirectory(dir);
            await using (FileStream fs = new(writingPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(fs, completion,
                    CompletionJsonContext.Default.ResearchRunCompletion, cancellationToken).ConfigureAwait(false);
            }
            if (File.Exists(finalPath)) File.Delete(finalPath);
            File.Move(writingPath, finalPath);
            return ApiResponse.Ok();
        }
        catch (Exception ex)
        {
            try { if (File.Exists(writingPath)) File.Delete(writingPath); } catch { /* best-effort */ }
            return ApiResponse.Fail(
                $"completion.store.save.failed: {ex.GetType().Name}: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
    }

    /// <inheritdoc />
    public async Task<ApiResponse<ResearchRunCompletion>> GetAsync(string runId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<ResearchRunCompletion>.Fail(
                resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        string path = Path.Combine(resolved.Data.OwnedFolder, CompletionFileName);
        try
        {
            if (ResearchPathProbe.Inspect(pathProbe, path) is not FileAttributes attributes ||
                (attributes & FileAttributes.Directory) != 0)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    $"completion.store.notFound: no completion record for runId '{resolved.Data.CanonicalId}'.",
                    kind: ApiErrorKind.NotFound);
            await using FileStream fs = File.OpenRead(path);
            ResearchRunCompletion? value = await JsonSerializer.DeserializeAsync(
                fs, CompletionJsonContext.Default.ResearchRunCompletion, cancellationToken).ConfigureAwait(false);
            if (value is null)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    $"completion.store.malformed: '{path}' deserialised to null.",
                    kind: ApiErrorKind.InvalidArgument);
            // Identity binding on load: refuse a tampered completion
            // record whose embedded RunId no longer matches the owned
            // folder's canonical id. NotFound surface deliberately.
            if (!string.Equals(value.RunId, resolved.Data.CanonicalId, StringComparison.Ordinal))
                return ApiResponse<ResearchRunCompletion>.Fail(
                    ResearchIdentity.IdentityMismatchError("completion", resolved.Data.CanonicalId),
                    kind: ApiErrorKind.NotFound);
            return ApiResponse<ResearchRunCompletion>.Ok(value);
        }
        catch (JsonException ex)
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"completion.store.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                "completion.store.accessDenied: could not safely access the completion record.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }
}
