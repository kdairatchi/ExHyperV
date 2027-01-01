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

    private const string AlreadyPublishedCode = "completion.alreadyPublished";

    private readonly ResearchSettings settings;
    private readonly IResearchPathProbe pathProbe;
    private readonly TimeSpan transactionTimeout;

    /// <summary>Creates a store rooted at <paramref name="settings"/>'s configured evidence path.</summary>
    public ResearchCompletionStore(ResearchSettings settings)
        : this(settings, ResearchPathProbe.Instance, ResearchRunTransaction.DefaultTimeout) { }

    internal ResearchCompletionStore(ResearchSettings settings, IResearchPathProbe pathProbe)
        : this(settings, pathProbe, ResearchRunTransaction.DefaultTimeout) { }

    internal ResearchCompletionStore(ResearchSettings settings, IResearchPathProbe pathProbe, TimeSpan transactionTimeout)
    {
        this.pathProbe = pathProbe;
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
        this.transactionTimeout = transactionTimeout;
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
        using ResearchRunTransaction? transaction = await ResearchRunTransaction.AcquireAsync(
            dir, transactionTimeout, cancellationToken).ConfigureAwait(false);
        if (transaction is null)
            return ApiResponse.Fail("completion.store.save.timeout: another operation on the run is still active.",
                kind: ApiErrorKind.OperationFailed)
                .WithDiagnostic(CoreErrorCode.OperationTimedOut);

        string finalPath = Path.Combine(dir, CompletionFileName);
        string marker = Path.Combine(dir, ResearchEvidenceBundleWriter.ManifestSha256FileName);
        var inventory = new SafeBundleInventory(dir, cancellationToken, pathProbe);
        try
        {
            if (inventory.IsFile(finalPath) || inventory.IsFile(marker))
                return AlreadyPublished();

            await AtomicResearchManifest.PublishAsync(finalPath, completion, pathProbe,
                static (stream, value, token) => JsonSerializer.SerializeAsync(
                    stream, value, CompletionJsonContext.Default.ResearchRunCompletion, token),
                cancellationToken, overwrite: false).ConfigureAwait(false);
            return ApiResponse.Ok();
        }
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            return ApiResponse.Fail($"{SafeBundleInventory.UnsafeLinkCode}: could not safely publish the completion record.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return ApiResponse.Fail(
                $"completion.store.save.failed: {ex.GetType().Name}: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
    }

    private static ApiResponse AlreadyPublished() => ApiResponse.Fail(
        $"{AlreadyPublishedCode}: this run already has a published completion or committed evidence.",
        kind: ApiErrorKind.Conflict);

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
            var inventory = new SafeBundleInventory(resolved.Data.OwnedFolder, cancellationToken, pathProbe);
            if (!inventory.IsFile(path))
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
        catch (IOException ex) when (ReparsePointSafety.IsReparseRejection(ex))
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"{SafeBundleInventory.UnsafeLinkCode}: could not safely access the completion record.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                "completion.store.accessDenied: could not safely access the completion record.",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }
}
