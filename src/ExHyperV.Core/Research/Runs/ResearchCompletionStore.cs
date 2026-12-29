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

    /// <summary>Creates a store rooted at <paramref name="settings"/>'s configured evidence path.</summary>
    public ResearchCompletionStore(ResearchSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <inheritdoc />
    public async Task<ApiResponse> SaveAsync(string runId, ResearchRunCompletion completion, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(runId))
            return ApiResponse.Fail("completion.store.runId.required: runId must not be empty.",
                kind: ApiErrorKind.InvalidArgument);
        ArgumentNullException.ThrowIfNull(completion);

        string dir = GetRunDirectory(runId);
        Directory.CreateDirectory(dir);
        string finalPath = Path.Combine(dir, CompletionFileName);
        string writingPath = finalPath + WritingSuffix;

        try
        {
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
        if (string.IsNullOrWhiteSpace(runId))
            return ApiResponse<ResearchRunCompletion>.Fail(
                "completion.store.runId.required: runId must not be empty.",
                kind: ApiErrorKind.InvalidArgument);

        string path = Path.Combine(GetRunDirectory(runId), CompletionFileName);
        if (!File.Exists(path))
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"completion.store.notFound: no completion record for runId '{runId}'.",
                kind: ApiErrorKind.NotFound);

        try
        {
            await using FileStream fs = File.OpenRead(path);
            ResearchRunCompletion? value = await JsonSerializer.DeserializeAsync(
                fs, CompletionJsonContext.Default.ResearchRunCompletion, cancellationToken).ConfigureAwait(false);
            if (value is null)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    $"completion.store.malformed: '{path}' deserialised to null.",
                    kind: ApiErrorKind.InvalidArgument);
            return ApiResponse<ResearchRunCompletion>.Ok(value);
        }
        catch (JsonException ex)
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"completion.store.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
    }

    private string GetRunDirectory(string runId) => Path.Combine(settings.Paths.Evidence, runId);
}
