using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <summary>
/// File-backed <see cref="IResearchRunService"/>. Each run lives in its own
/// folder under <c>Paths.Evidence/&lt;runId&gt;/</c>, with the manifest at
/// <c>run.json</c> in that folder.
/// </summary>
public sealed class ResearchRunService : IResearchRunService
{
    /// <summary>The manifest file name inside each run folder.</summary>
    public const string ManifestFileName = "run.json";

    private readonly ResearchSettings settings;
    private readonly IResearchPathProbe pathProbe;
    private readonly Func<Stream, Run, CancellationToken, Task> serialize;
    private readonly TimeSpan mutationTimeout;

    /// <summary>Create a service rooted at <see cref="ResearchSettings.Default"/>.</summary>
    public ResearchRunService() : this(ResearchSettings.Default) { }

    /// <summary>Create a service rooted at <paramref name="settings"/>.</summary>
    public ResearchRunService(ResearchSettings settings)
        : this(settings, ResearchPathProbe.Instance) { }

    internal ResearchRunService(ResearchSettings settings, IResearchPathProbe pathProbe,
        Func<Stream, Run, CancellationToken, Task>? serialize = null, TimeSpan? mutationTimeout = null)
    {
        this.pathProbe = pathProbe;
        this.mutationTimeout = mutationTimeout ?? ResearchRunTransaction.DefaultTimeout;
        if (this.mutationTimeout < TimeSpan.Zero || this.mutationTimeout.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(mutationTimeout));
        this.serialize = serialize ?? ((stream, run, token) =>
            JsonSerializer.SerializeAsync(stream, run, RunJsonContext.Default.Run, token));
        ArgumentNullException.ThrowIfNull(settings);
        this.settings = settings;
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Run>> PlanAsync(ResolvedProfile resolved, string labId, IReadOnlyList<ProfileValidationFinding>? findings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        // The labId is a cross-service reference that will later be used by
        // the lab service as a filesystem key. Validate here so a planted
        // reference cannot be persisted.
        ApiResponse<ResolvedResearchPath> labResolved = ResearchIdentity.ResolveLab(settings, labId);
        if (!labResolved.Success || labResolved.Data is null)
            return ApiResponse<Run>.Fail(labResolved.Error!, kind: labResolved.ErrorKind, exception: labResolved.Exception);
        labId = labResolved.Data.CanonicalId;

        string runId = Guid.CreateVersion7().ToString("D");
        DateTime now = DateTime.UtcNow;
        Run run = new(
            RunId: runId,
            ProfileId: resolved.Profile.Id,
            ResolvedProfileSha256: resolved.Sha256,
            LabId: labId,
            CreatedAtUtc: now,
            StartedAtUtc: null,
            FinishedAtUtc: null,
            State: RunState.Planned,
            TerminalReason: null,
            RequiredConfirmations: resolved.Profile.Confirmations is { Count: > 0 } c ? [.. c] : [],
            Findings: findings is { Count: > 0 } f ? [.. f] : [],
            Confirmations: [],
            Steps: BuildPendingSteps(resolved.Profile),
            EvidencePaths: []);

        ApiResponse<Run> written = await WriteAsync(run, cancellationToken).ConfigureAwait(false);
        return written;
    }

    /// <inheritdoc/>
    public async Task<ApiResponse<Run>> GetAsync(string runId, CancellationToken cancellationToken = default)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<Run>.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        string manifestPath = Path.Combine(resolved.Data.OwnedFolder, ManifestFileName);
        try
        {
            if (ResearchPathProbe.Inspect(pathProbe, manifestPath) is not FileAttributes attributes ||
                (attributes & FileAttributes.Directory) != 0)
                return ApiResponse<Run>.Fail($"run.notFound: no manifest for runId '{resolved.Data.CanonicalId}'.",
                    kind: ApiErrorKind.NotFound);
            await using FileStream stream = new(manifestPath, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete);
            Run? run = await JsonSerializer.DeserializeAsync(stream, RunJsonContext.Default.Run, cancellationToken).ConfigureAwait(false);
            if (run is null)
                return ApiResponse<Run>.Fail($"run.manifest.null: manifest for '{resolved.Data.CanonicalId}' deserialised to null.",
                    kind: ApiErrorKind.InvalidArgument);
            // Ownership binding: refuse a planted manifest whose embedded id
            // does not match the resolved canonical id. NotFound surface
            // deliberately — enumeration must not reveal planted paths.
            if (!string.Equals(run.RunId, resolved.Data.CanonicalId, StringComparison.Ordinal))
                return ApiResponse<Run>.Fail(
                    ResearchIdentity.IdentityMismatchError("run", resolved.Data.CanonicalId),
                    kind: ApiErrorKind.NotFound);
            return ApiResponse<Run>.Ok(run);
        }
        catch (JsonException ex)
        {
            return ApiResponse<Run>.Fail($"run.manifest.malformed: {ex.Message}",
                kind: ApiErrorKind.InvalidArgument, exception: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ApiResponse<Run>.Fail("run.manifest.accessDenied: could not safely read the run manifest.",
                exception: ex, kind: ApiErrorKind.AccessDenied);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> ListRunIds()
    {
        string root = Path.GetFullPath(settings.Paths.Evidence);
        if (ResearchPathProbe.Inspect(pathProbe, root) is not FileAttributes attributes ||
            (attributes & FileAttributes.Directory) == 0) return [];

        List<string> ids = [];
        foreach (string dir in Directory.EnumerateDirectories(root))
        {
            string id = Path.GetFileName(dir);
            if (GetAsync(id).GetAwaiter().GetResult().Success)
                ids.Add(id);
        }
        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> AddConfirmationAsync(string runId, string key, string? acknowledgedBy = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(key))
            return Task.FromResult(ApiResponse<Run>.Fail("run.confirmation.key.required: confirmation key must not be empty.",
                kind: ApiErrorKind.InvalidArgument));

        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Planned)
                return ApiResponse<Run>.Fail(
                    $"run.confirmation.wrongState: confirmations can only be added while the run is Planned (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);

            List<RunConfirmation> next = [.. run.Confirmations.Where(c => c.Key != key)];
            next.Add(new RunConfirmation(key, DateTime.UtcNow, acknowledgedBy));
            return ApiResponse<Run>.Ok(run with { Confirmations = next });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> AcknowledgeWarningAsync(string runId, string code, string reason, string? acknowledgedBy = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            return Task.FromResult(ApiResponse<Run>.Fail("run.warning.code.required: finding code must not be empty.",
                kind: ApiErrorKind.InvalidArgument));
        if (string.IsNullOrWhiteSpace(reason))
            return Task.FromResult(ApiResponse<Run>.Fail("run.warning.reason.required: a rationale is required when ack'ing a warning.",
                kind: ApiErrorKind.InvalidArgument));

        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Planned)
                return ApiResponse<Run>.Fail(
                    $"run.warning.wrongState: warning acks can only be added while the run is Planned (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);

            ProfileValidationFinding? target = null;
            foreach (ProfileValidationFinding f in run.Findings)
            {
                if (f.Code == code && f.Severity == ValidationSeverity.Warning)
                {
                    target = f;
                    break;
                }
            }
            if (target is null)
                return ApiResponse<Run>.Fail(
                    $"run.warning.unknown: no Warning-severity finding with code '{code}' is pinned on this run.",
                    kind: ApiErrorKind.NotFound);

            List<RunConfirmation> next = [.. run.Confirmations.Where(c => c.Key != code)];
            next.Add(new RunConfirmation(
                Key: code,
                AcknowledgedAtUtc: DateTime.UtcNow,
                AcknowledgedBy: acknowledgedBy,
                Severity: ValidationSeverity.Warning,
                Reason: reason));
            return ApiResponse<Run>.Ok(run with { Confirmations = next });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> StartAsync(string runId, CancellationToken cancellationToken = default)
    {
        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Planned)
                return ApiResponse<Run>.Fail(
                    $"run.start.wrongState: start requires Planned state (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);

            HashSet<string> acked = new(run.Confirmations.Select(c => c.Key), StringComparer.Ordinal);
            List<string> missingProfile = [];
            foreach (string required in run.RequiredConfirmations)
            {
                if (!acked.Contains(required)) missingProfile.Add(required);
            }
            List<string> missingWarnings = [];
            foreach (ProfileValidationFinding f in run.Findings)
            {
                if (f.Severity == ValidationSeverity.Warning && !acked.Contains(f.Code))
                    missingWarnings.Add(f.Code);
            }

            if (missingProfile.Count > 0)
                return ApiResponse<Run>.Fail(
                    $"run.start.missingConfirmations: these profile confirmations have not been acknowledged yet: {string.Join(", ", missingProfile)}.",
                    kind: ApiErrorKind.InvalidState);
            if (missingWarnings.Count > 0)
                return ApiResponse<Run>.Fail(
                    $"run.start.missingWarningAcks: these warning findings have not been acknowledged yet: {string.Join(", ", missingWarnings)}.",
                    kind: ApiErrorKind.InvalidState);

            return ApiResponse<Run>.Ok(run with
            {
                State = RunState.Running,
                StartedAtUtc = DateTime.UtcNow,
            });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> RecordStepAsync(string runId, RunStepOutcome outcome, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        if (string.IsNullOrWhiteSpace(outcome.StepId))
            return Task.FromResult(ApiResponse<Run>.Fail("run.step.id.required: step id must not be empty.",
                kind: ApiErrorKind.InvalidArgument));

        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Running)
                return ApiResponse<Run>.Fail(
                    $"run.recordStep.wrongState: step outcomes can only be recorded while Running (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);

            List<RunStepOutcome> next = [.. run.Steps.Where(s => s.StepId != outcome.StepId)];
            next.Add(outcome);
            // Keep profile declaration order where possible: if the stepId was in
            // the original list, put the new outcome at its index.
            int originalIndex = -1;
            for (int i = 0; i < run.Steps.Count; i++)
            {
                if (run.Steps[i].StepId == outcome.StepId) { originalIndex = i; break; }
            }
            if (originalIndex >= 0)
            {
                next.Remove(outcome);
                next.Insert(originalIndex, outcome);
            }
            return ApiResponse<Run>.Ok(run with { Steps = next });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> CompleteAsync(string runId, CancellationToken cancellationToken = default)
    {
        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Running)
                return ApiResponse<Run>.Fail(
                    $"run.complete.wrongState: Complete requires Running state (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);
            return ApiResponse<Run>.Ok(run with
            {
                State = RunState.Completed,
                FinishedAtUtc = DateTime.UtcNow,
            });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> CancelAsync(string runId, string? reason = null, CancellationToken cancellationToken = default)
    {
        return TransformAsync(runId, run =>
        {
            if (IsTerminal(run.State))
                return ApiResponse<Run>.Fail(
                    $"run.cancel.terminal: Cancel is not valid in terminal state {run.State}.",
                    kind: ApiErrorKind.InvalidState);
            return ApiResponse<Run>.Ok(run with
            {
                State = RunState.Cancelled,
                FinishedAtUtc = DateTime.UtcNow,
                TerminalReason = reason,
            });
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<ApiResponse<Run>> ErrorAsync(string runId, string errorCode, string errorMessage, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
            return Task.FromResult(ApiResponse<Run>.Fail("run.error.code.required: errorCode must not be empty.",
                kind: ApiErrorKind.InvalidArgument));

        return TransformAsync(runId, run =>
        {
            if (run.State != RunState.Running)
                return ApiResponse<Run>.Fail(
                    $"run.error.wrongState: Error requires Running state (currently {run.State}).",
                    kind: ApiErrorKind.InvalidState);
            return ApiResponse<Run>.Ok(run with
            {
                State = RunState.Errored,
                FinishedAtUtc = DateTime.UtcNow,
                TerminalReason = $"{errorCode}: {errorMessage}",
            });
        }, cancellationToken);
    }

    private static bool IsTerminal(RunState state) =>
        state is RunState.Completed or RunState.Cancelled or RunState.Errored;

    private static IReadOnlyList<RunStepOutcome> BuildPendingSteps(Profile profile)
    {
        if (profile.Steps.Count == 0) return [];
        List<RunStepOutcome> steps = new(profile.Steps.Count);
        foreach (ProfileStep step in profile.Steps)
        {
            steps.Add(new RunStepOutcome(step.Id, RunStepState.Pending));
        }
        return steps;
    }

    private async Task<ApiResponse<Run>> TransformAsync(string runId, Func<Run, ApiResponse<Run>> transform, CancellationToken cancellationToken)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, runId);
        if (!resolved.Success || resolved.Data is null) return ApiResponse<Run>.FromFailure(resolved);

        using ResearchRunTransaction? transaction = await ResearchRunTransaction.AcquireAsync(
            resolved.Data.OwnedFolder, mutationTimeout, cancellationToken).ConfigureAwait(false);
        if (transaction is null)
            return ApiResponse<Run>.Fail("run.transaction.timeout: another update to this run is still active.",
                kind: ApiErrorKind.OperationFailed)
                .WithDiagnostic(CoreErrorCode.OperationTimedOut);

        ApiResponse<Run> loaded = await GetAsync(resolved.Data.CanonicalId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null) return loaded;

        ApiResponse<Run> transformed = transform(loaded.Data);
        if (!transformed.Success || transformed.Data is null) return transformed;

        return await WriteAsync(transformed.Data, cancellationToken).ConfigureAwait(false);
    }

    private async Task<ApiResponse<Run>> WriteAsync(Run run, CancellationToken cancellationToken)
    {
        ApiResponse<ResolvedResearchPath> resolved = ResearchIdentity.ResolveRun(settings, run.RunId);
        if (!resolved.Success || resolved.Data is null)
            return ApiResponse<Run>.Fail(resolved.Error!, kind: resolved.ErrorKind, exception: resolved.Exception);

        try
        {
            string manifestPath = Path.Combine(resolved.Data.OwnedFolder, ManifestFileName);
            await AtomicResearchManifest.PublishAsync(manifestPath, run, pathProbe, serialize, cancellationToken)
                .ConfigureAwait(false);
            return ApiResponse<Run>.Ok(run);
        }
        catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException)
        {
            return ApiResponse<Run>.Fail($"run.manifest.writeFailed: {ex.Message}",
                kind: ApiErrorKind.OperationFailed, exception: ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiResponse<Run>.Fail($"run.manifest.accessDenied: {ex.Message}",
                kind: ApiErrorKind.AccessDenied, exception: ex);
        }
    }
}
