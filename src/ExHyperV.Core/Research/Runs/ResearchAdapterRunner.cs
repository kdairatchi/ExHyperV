using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Tools;

namespace ExHyperV.Research;

/// <inheritdoc />
public sealed class ResearchAdapterRunner : IResearchAdapterRunner
{
    private static readonly HashSet<string> AdapterMappedTypes = new(StringComparer.Ordinal)
    {
        "preflight", "run", "collect", "sanitize",
    };

    private static readonly HashSet<string> LabLevelTypes = new(StringComparer.Ordinal)
    {
        "provision", "reset",
    };

    // Per-runId exclusivity: ONLY ONE execution per runId in a process at a time.
    // The lock is acquired after arg validation and released on exit. Together with
    // the terminal-state guard (a completed/errored/cancelled run cannot re-execute),
    // this makes duplicate and concurrent execute attempts fail-closed before any
    // adapter is invoked.
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> executionClaims =
        new(StringComparer.Ordinal);

    private readonly IResearchRunService runService;
    private readonly IToolAdapterRegistry registry;
    private readonly IResearchCompletionStore? completionStore;
    private readonly TimeSpan cancellationCleanupBudget;

    /// <summary>Create a runner. Dependencies are DI-friendly.</summary>
    /// <param name="runService">Persists run lifecycle transitions and step outcomes.</param>
    /// <param name="registry">Registered tool adapters the profile may invoke.</param>
    /// <param name="completionStore">
    /// Optional authoritative store for the <see cref="ResearchRunCompletion"/>.
    /// When non-null, the runner persists the completion record on every
    /// terminal outcome; the evidence service later reads that record during
    /// finalize instead of trusting caller-supplied data.
    /// </param>
    public ResearchAdapterRunner(
        IResearchRunService runService,
        IToolAdapterRegistry registry,
        IResearchCompletionStore? completionStore = null)
        : this(runService, registry, completionStore, TimeSpan.FromSeconds(30))
    {
    }

    internal ResearchAdapterRunner(IResearchRunService runService, IToolAdapterRegistry registry,
        IResearchCompletionStore? completionStore, TimeSpan cancellationCleanupBudget)
    {
        ArgumentNullException.ThrowIfNull(runService);
        ArgumentNullException.ThrowIfNull(registry);
        this.runService = runService;
        this.registry = registry;
        this.completionStore = completionStore;
        if (cancellationCleanupBudget <= TimeSpan.Zero || cancellationCleanupBudget.TotalMilliseconds > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(cancellationCleanupBudget));
        this.cancellationCleanupBudget = cancellationCleanupBudget;
    }

    /// <inheritdoc />
    public async Task<ApiResponse<ResearchRunCompletion>> ExecuteAsync(
        string runId,
        ResolvedProfile profile,
        AdapterInput primaryInput,
        string bundleRoot,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(runId))
            return ApiResponse<ResearchRunCompletion>.Fail(
                "adapter.runner.runId.required: runId must be a non-empty string.",
                kind: ApiErrorKind.InvalidArgument);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(primaryInput);
        if (string.IsNullOrEmpty(bundleRoot))
            return ApiResponse<ResearchRunCompletion>.Fail(
                "adapter.runner.bundleRoot.required: bundleRoot must be a non-empty path.",
                kind: ApiErrorKind.InvalidArgument);

        cancellationToken.ThrowIfCancellationRequested();

        // TimeSpan.Zero: claim or fail immediately — no cancellation token on the
        // Wait itself. Request cancellation is checked before starting execution.
        SemaphoreSlim claim = executionClaims.GetOrAdd(runId, static _ => new SemaphoreSlim(1, 1));
        if (!await claim.WaitAsync(TimeSpan.Zero).ConfigureAwait(false))
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"adapter.runner.exclusivity: run '{runId}' is already executing in this process. Concurrent execution of the same run is refused.",
                kind: ApiErrorKind.Conflict);

        try
        {
            return await ExecuteCoreAsync(runId, profile, primaryInput, bundleRoot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            claim.Release();
        }
    }

    private async Task<ApiResponse<ResearchRunCompletion>> ExecuteCoreAsync(
        string runId,
        ResolvedProfile profile,
        AdapterInput primaryInput,
        string bundleRoot,
        CancellationToken cancellationToken)
    {
        // Build adapter → side map from the profile's declaration. Manual-side
        // tools are descriptor-only (T12 fills content) and are NEVER resolved
        // in the registry — the runner never invokes their methods, so an absent
        // adapter implementation is not a run-time failure.
        IReadOnlyList<ProfileTool> tools = profile.Profile.Tools ?? [];
        Dictionary<string, string> sideByAdapterId = new(StringComparer.Ordinal);
        foreach (ProfileTool tool in tools)
            sideByAdapterId[tool.Adapter] = tool.Side ?? string.Empty;

        // Resolve host/guest tools BEFORE Start — fail fast. Manual-side tools skipped.
        Dictionary<string, IToolAdapter> adaptersById = new(StringComparer.Ordinal);
        foreach (ProfileTool tool in tools)
        {
            if (string.Equals(tool.Side, "manual", StringComparison.Ordinal)) continue;
            if (adaptersById.ContainsKey(tool.Adapter)) continue;
            ApiResponse<IToolAdapter> resolve = registry.Resolve(tool.Adapter);
            if (!resolve.Success)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    resolve.Error ?? $"adapter.runner.registry.notFound: adapter '{tool.Adapter}'.",
                    kind: resolve.ErrorKind);
            adaptersById[tool.Adapter] = resolve.Data!;
        }

        // Also verify every step referencing a specific adapter resolves — but
        // refuse any executable-type step that targets a manual-side tool.
        // Manual-side tools are not callable through the runner.
        foreach (ProfileStep step in profile.Profile.Steps)
        {
            if (step.Adapter is null) continue;
            if (!AdapterMappedTypes.Contains(step.Type)) continue;

            if (sideByAdapterId.TryGetValue(step.Adapter, out string? declaredSide) &&
                string.Equals(declaredSide, "manual", StringComparison.Ordinal))
            {
                return ApiResponse<ResearchRunCompletion>.Fail(
                    $"adapter.runner.step.manualAdapterInExecutable: step '{step.Id}' has type '{step.Type}' but targets manual-side tool '{step.Adapter}'. Manual-side tools are descriptor-only and cannot be invoked by the runner.",
                    kind: ApiErrorKind.InvalidState);
            }

            if (adaptersById.ContainsKey(step.Adapter)) continue;
            ApiResponse<IToolAdapter> resolve = registry.Resolve(step.Adapter);
            if (!resolve.Success)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    resolve.Error ?? $"adapter.runner.step.adapterNotFound: step '{step.Id}' refers to adapter '{step.Adapter}'.",
                    kind: resolve.ErrorKind);
            adaptersById[step.Adapter] = resolve.Data!;
        }

        // Load the run — profile-integrity and state checks before we touch anything.
        ApiResponse<Run> loaded = await runService.GetAsync(runId, cancellationToken).ConfigureAwait(false);
        if (!loaded.Success || loaded.Data is null)
            return ApiResponse<ResearchRunCompletion>.Fail(
                loaded.Error ?? "adapter.runner.run.notFound",
                kind: loaded.ErrorKind);

        Run current = loaded.Data;
        if (!string.Equals(current.ProfileId, profile.Profile.Id, StringComparison.Ordinal))
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"adapter.runner.profile.mismatchId: run '{runId}' was planned against profile '{current.ProfileId}', but caller supplied '{profile.Profile.Id}'.",
                kind: ApiErrorKind.InvalidState);
        if (!string.Equals(current.ResolvedProfileSha256, profile.Sha256, StringComparison.Ordinal))
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"adapter.runner.profile.mismatchHash: run '{runId}' was planned against resolved profile sha256 '{current.ResolvedProfileSha256}', but caller supplied '{profile.Sha256}'. Re-resolve the profile and plan a new run rather than substituting.",
                kind: ApiErrorKind.InvalidState);

        cancellationToken.ThrowIfCancellationRequested();

        // State-aware: Planned triggers StartAsync (confirmation gate). Running is a
        // caller that already invoked research_run_start separately — skip StartAsync.
        // Any terminal state is a replay attempt — refuse.
        if (current.State == RunState.Planned)
        {
            ApiResponse<Run> start = await runService.StartAsync(runId, cancellationToken).ConfigureAwait(false);
            if (!start.Success)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    start.Error ?? "adapter.runner.start.failed",
                    kind: start.ErrorKind);
        }
        else if (current.State != RunState.Running)
        {
            return ApiResponse<ResearchRunCompletion>.Fail(
                $"adapter.runner.start.terminalState: run '{runId}' is in terminal state '{current.State}'. A completed, errored or cancelled run cannot be re-executed; plan a new run.",
                kind: ApiErrorKind.InvalidState);
        }

        Dictionary<string, List<AdapterPhaseRecord>> phasesByAdapter = new(StringComparer.Ordinal);
        foreach (IToolAdapter adapter in adaptersById.Values)
            phasesByAdapter[adapter.Metadata.Id] = [];

        // Per-adapter output threading: Run → Collect → Sanitize read the previous phase's output.
        Dictionary<string, AdapterOutput> lastOutputByAdapter = new(StringComparer.Ordinal);

        bool stepFailed = false;
        string? firstErrorCode = null;
        string? firstErrorMessage = null;

        HashSet<string> touched = new(StringComparer.Ordinal);
        HashSet<string> cleaned = new(StringComparer.Ordinal);
        string? cleaningAdapterId = null;
        Task<ApiResponse>? pendingCleanup = null;
        ApiResponse<Run> terminal;
        RunState finalState = RunState.Completed;
        try
        {
            await ExecuteStepsAsync().ConfigureAwait(false);

            foreach (IToolAdapter adapter in adaptersById.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string adapterId = adapter.Metadata.Id;
                string adapterDir = Path.Combine(bundleRoot, "artifacts", adapterId);
                touched.Add(adapterId);
                cleaningAdapterId = adapterId;
                pendingCleanup = Task.Run(() => adapter.CleanupAsync(adapterDir, cancellationToken));
                var cleanup = await ObserveCleanupAsync(pendingCleanup, cancellationToken).ConfigureAwait(false);
                phasesByAdapter[adapterId].Add(cleanup);
                cleaned.Add(adapterId);
                cleaningAdapterId = null;
                pendingCleanup = null;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (stepFailed)
            {
                finalState = RunState.Errored;
                terminal = await runService.ErrorAsync(runId, firstErrorCode ?? "adapter.runner.step.failed",
                    firstErrorMessage ?? "A step failed; see per-step outcomes for detail.", cancellationToken).ConfigureAwait(false);
            }
            else
            {
                terminal = await runService.CompleteAsync(runId, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException cancellation)
        {
            using var budget = new CancellationTokenSource(cancellationCleanupBudget);
            CancellationToken cleanupToken = budget.Token;
            await Task.WhenAll(adaptersById.Values
                .Where(adapter => touched.Contains(adapter.Metadata.Id) && !cleaned.Contains(adapter.Metadata.Id))
                .Select(async adapter =>
                {
                    string adapterId = adapter.Metadata.Id;
                    string adapterDir = Path.Combine(bundleRoot, "artifacts", adapterId);
                    var inFlight = adapterId == cleaningAdapterId ? pendingCleanup : null;
                    var cleanup = await RecoverCleanupAsync(adapter, adapterDir, inFlight, cleanupToken).ConfigureAwait(false);
                    phasesByAdapter[adapterId].Add(cleanup);
                })).ConfigureAwait(false);

            try
            {
                var cancelled = await runService.CancelAsync(runId, "Execution was cancelled.", CancellationToken.None).ConfigureAwait(false);
                if (cancelled.Success || (await runService.GetAsync(runId, CancellationToken.None).ConfigureAwait(false)).Data?.State == RunState.Cancelled)
                {
                    if (completionStore is not null)
                    {
                        var saved = await completionStore.SaveAsync(runId, MakeCompletion(RunState.Cancelled), CancellationToken.None)
                            .ConfigureAwait(false);
                        if (!saved.Success) cancellation.Data["ResearchCancellationPersistence"] = saved.Error;
                    }
                }
                else
                {
                    cancellation.Data["ResearchCancellationPersistence"] = cancelled.Error;
                }
            }
            catch (Exception recoveryError)
            {
                cancellation.Data["ResearchCancellationPersistence"] = recoveryError;
            }
            throw;
        }

        if (!terminal.Success)
        {
            // A separate Cancel call can win the terminal transition without
            // cancelling this request's token. Persist the state it committed.
            var authoritative = await runService.GetAsync(runId, CancellationToken.None).ConfigureAwait(false);
            if (authoritative.Data?.State != RunState.Cancelled)
                return ApiResponse<ResearchRunCompletion>.FromFailure(terminal);
            finalState = RunState.Cancelled;
        }

        ResearchRunCompletion completion = MakeCompletion(finalState);
        if (completionStore is not null)
        {
            // The terminal transition has committed. A late request cancellation
            // must not prevent its Completion from reaching the store.
            ApiResponse save = await completionStore.SaveAsync(runId, completion, CancellationToken.None).ConfigureAwait(false);
            if (!save.Success)
                return ApiResponse<ResearchRunCompletion>.Fail(
                    $"adapter.runner.completion.saveFailed: {save.Error}",
                    kind: save.ErrorKind);
        }
        return ApiResponse<ResearchRunCompletion>.Ok(completion);

        ResearchRunCompletion MakeCompletion(RunState state) =>
            new(runId, state, adaptersById.Values.Select(adapter => new AdapterRunRecord(
                adapter.Metadata.Id, adapter.Metadata, phasesByAdapter[adapter.Metadata.Id])).ToArray());

        async Task ExecuteStepsAsync()
        {
            foreach (ProfileStep step in profile.Profile.Steps)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RunStepOutcome outcome;

                if (stepFailed)
                {
                    outcome = new RunStepOutcome(step.Id, RunStepState.Skipped);
                    await runService.RecordStepAsync(runId, outcome, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (LabLevelTypes.Contains(step.Type))
                {
                    outcome = new RunStepOutcome(
                        step.Id, RunStepState.Skipped,
                        StartedAtUtc: DateTime.UtcNow,
                        FinishedAtUtc: DateTime.UtcNow,
                        ErrorCode: "adapter.runner.step.labLevel",
                        ErrorMessage: $"Step '{step.Id}' type '{step.Type}' is lab-level; the adapter runner does not drive it.");
                    await runService.RecordStepAsync(runId, outcome, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (string.Equals(step.Type, "manual", StringComparison.Ordinal))
                {
                    DateTime now = DateTime.UtcNow;
                    outcome = new RunStepOutcome(step.Id, RunStepState.Succeeded, StartedAtUtc: now, FinishedAtUtc: now);
                    await runService.RecordStepAsync(runId, outcome, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                if (!AdapterMappedTypes.Contains(step.Type))
                {
                    outcome = new RunStepOutcome(
                        step.Id, RunStepState.Failed,
                        StartedAtUtc: DateTime.UtcNow, FinishedAtUtc: DateTime.UtcNow,
                        ErrorCode: "adapter.runner.step.typeUnknown",
                        ErrorMessage: $"Step '{step.Id}' has unknown type '{step.Type}'.");
                    await runService.RecordStepAsync(runId, outcome, cancellationToken).ConfigureAwait(false);
                    stepFailed = true;
                    firstErrorCode ??= "adapter.runner.step.typeUnknown";
                    firstErrorMessage ??= outcome.ErrorMessage;
                    continue;
                }

                // Build the target adapter list for this step.
                IToolAdapter[] targets = step.Adapter is null
                    ? [.. adaptersById.Values]
                    : [adaptersById[step.Adapter]];

                DateTime stepStart = DateTime.UtcNow;
                string? stepErrCode = null;
                string? stepErrMessage = null;

                foreach (IToolAdapter adapter in targets)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string adapterDir = Path.Combine(bundleRoot, "artifacts", adapter.Metadata.Id);
                    Directory.CreateDirectory(adapterDir);

                    touched.Add(adapter.Metadata.Id);
                    (AdapterOutput? Output, string? ErrorCode, string? ErrorMessage) phaseResult;
                    try
                    {
                        phaseResult = await InvokePhaseAsync(step.Type, adapter, primaryInput, lastOutputByAdapter,
                            adapterDir, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        phasesByAdapter[adapter.Metadata.Id].Add(new AdapterPhaseRecord(
                            step.Type, step.Id, false, null, "adapter.runner.cancelled", "Execution was cancelled."));
                        throw;
                    }

                    var (output, errCode, errMessage) = phaseResult;

                    phasesByAdapter[adapter.Metadata.Id].Add(new AdapterPhaseRecord(
                        Phase: step.Type,
                        StepId: step.Id,
                        Succeeded: errCode is null,
                        Output: output,
                        ErrorCode: errCode,
                        ErrorMessage: errMessage));

                    if (output is not null) lastOutputByAdapter[adapter.Metadata.Id] = output;

                    if (errCode is not null && stepErrCode is null)
                    {
                        stepErrCode = errCode;
                        stepErrMessage = errMessage;
                    }
                }

                outcome = stepErrCode is null
                    ? new RunStepOutcome(step.Id, RunStepState.Succeeded, StartedAtUtc: stepStart, FinishedAtUtc: DateTime.UtcNow)
                    : new RunStepOutcome(step.Id, RunStepState.Failed,
                        StartedAtUtc: stepStart,
                        FinishedAtUtc: DateTime.UtcNow,
                        ErrorCode: stepErrCode,
                        ErrorMessage: stepErrMessage);
                await runService.RecordStepAsync(runId, outcome, cancellationToken).ConfigureAwait(false);

                if (stepErrCode is not null)
                {
                    stepFailed = true;
                    firstErrorCode ??= stepErrCode;
                    firstErrorMessage ??= stepErrMessage;
                }
            }

        }
    }

    private static async Task<AdapterPhaseRecord> RecoverCleanupAsync(
        IToolAdapter adapter, string adapterDir, Task<ApiResponse>? inFlight, CancellationToken budget)
    {
        Task<ApiResponse>? cleanup = inFlight;
        try
        {
            if (cleanup is not null)
            {
                try
                {
                    return await ObserveCleanupAsync(cleanup, budget).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!budget.IsCancellationRequested)
                {
                    // The request cancelled that attempt. Retry under the recovery token.
                }
            }

            cleanup = Task.Run(() => adapter.CleanupAsync(adapterDir, budget));
            return await ObserveCleanupAsync(cleanup, budget).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // A deadline bounds our wait. Non-cooperative adapter work may continue.
            if (cleanup is not null)
                _ = cleanup.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return budget.IsCancellationRequested
                ? new AdapterPhaseRecord("cleanup", null, false, null, "adapter.runner.cleanup.timeout",
                    "Cleanup did not finish within the cancellation budget.")
                : new AdapterPhaseRecord("cleanup", null, false, null, "adapter.runner.cleanup.cancelled",
                    "The adapter cancelled cleanup.");
        }
    }

    private static async Task<AdapterPhaseRecord> ObserveCleanupAsync(Task<ApiResponse> cleanup, CancellationToken cancellationToken)
    {
        try
        {
            var result = await cleanup.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new AdapterPhaseRecord("cleanup", null, result.Success, null,
                result.Success ? null : "adapter.runner.cleanup.failed", result.Success ? null : result.Error);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new AdapterPhaseRecord("cleanup", null, false, null, "adapter.runner.cleanup.threw",
                $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    private static async Task<(AdapterOutput? Output, string? ErrorCode, string? ErrorMessage)> InvokePhaseAsync(
        string stepType,
        IToolAdapter adapter,
        AdapterInput primaryInput,
        Dictionary<string, AdapterOutput> lastOutputByAdapter,
        string adapterDir,
        CancellationToken cancellationToken)
    {
        switch (stepType)
        {
            case "preflight":
            {
                ApiResponse<AdapterPreflightResult> result = await adapter.PreflightAsync(primaryInput, cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                    return (null, result.Error ?? "adapter.preflight.failed", result.Error);
                if (!result.Data!.Ready)
                    return (null, "adapter.preflight.notReady",
                        $"Preflight not ready: {string.Join("; ", result.Data.Findings.Select(f => $"{f.Code}={f.Severity}"))}.");
                return (null, null, null);
            }
            case "run":
            {
                ApiResponse<AdapterOutput> result = await adapter.RunAsync(primaryInput, adapterDir, cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                    return (null, result.Error ?? "adapter.run.failed", result.Error);
                return (result.Data, null, null);
            }
            case "collect":
            {
                AdapterOutput previous = lastOutputByAdapter.GetValueOrDefault(adapter.Metadata.Id, AdapterOutput.Empty);
                ApiResponse<AdapterOutput> result = await adapter.CollectAsync(previous, adapterDir, cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                    return (null, result.Error ?? "adapter.collect.failed", result.Error);
                return (result.Data, null, null);
            }
            case "sanitize":
            {
                AdapterOutput previous = lastOutputByAdapter.GetValueOrDefault(adapter.Metadata.Id, AdapterOutput.Empty);
                ApiResponse<AdapterOutput> result = await adapter.SanitizeAsync(previous, adapterDir, cancellationToken).ConfigureAwait(false);
                if (!result.Success)
                    return (null, result.Error ?? "adapter.sanitize.failed", result.Error);
                return (result.Data, null, null);
            }
            default:
                return (null, "adapter.runner.phase.unknown", $"Unknown phase for step type '{stepType}'.");
        }
    }
}
