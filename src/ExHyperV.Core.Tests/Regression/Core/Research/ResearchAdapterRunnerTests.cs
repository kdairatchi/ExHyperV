using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core;

/// <summary>
/// T09a — ResearchAdapterRunner orchestration. Drives IResearchRunService
/// step records, invokes adapters resolved from IToolAdapterRegistry,
/// handles failure, cancellation, and cleanup.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchAdapterRunnerTests
{
    private string bundleRoot = string.Empty;

    [TestInitialize]
    public void CreateIsolatedBundle()
    {
        bundleRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-RunnerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(bundleRoot);
    }

    [TestCleanup]
    public void RemoveIsolatedBundle()
    {
        try { Directory.Delete(bundleRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Execute_HappyPath_TwoStepsTwoAdapters_RecordsSuccessAndCompletes()
    {
        var runSvc = new StubRunService();
        var a = new RecordingAdapter("noop-a");
        var b = new RecordingAdapter("noop-b");
        var registry = new ToolAdapterRegistry([a, b]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop-a", "noop-b"],
            steps: [("s1", "preflight", null), ("s2", "run", null)]);

        var result = await runner.ExecuteAsync("run-1", profile, new AdapterInput("target", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Completed, result.Data!.FinalState);
        Assert.AreEqual(1, runSvc.StartCalls);
        Assert.AreEqual(1, runSvc.CompleteCalls);
        Assert.AreEqual(0, runSvc.ErrorCalls);
        CollectionAssert.AreEqual(
            new[] { ("s1", RunStepState.Succeeded), ("s2", RunStepState.Succeeded) },
            runSvc.StepOutcomes.Select(s => (s.StepId, s.State)).ToArray());
        // Each adapter saw PreflightAsync, RunAsync, CleanupAsync in that order.
        CollectionAssert.AreEqual(new[] { "PreflightAsync", "RunAsync", "CleanupAsync" }, a.Calls.ToArray());
        CollectionAssert.AreEqual(new[] { "PreflightAsync", "RunAsync", "CleanupAsync" }, b.Calls.ToArray());
    }

    [TestMethod]
    public async Task Execute_AdapterRunFails_RecordsFailedAndSkipsRemaining_CleanupStillRuns()
    {
        var runSvc = new StubRunService();
        var ok = new RecordingAdapter("noop-ok");
        var bad = new RecordingAdapter("noop-bad") { FailRun = true };
        var registry = new ToolAdapterRegistry([ok, bad]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop-ok", "noop-bad"],
            steps: [("s1", "run", null), ("s2", "collect", null)]);

        var result = await runner.ExecuteAsync("run-err", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, "Runner returns Ok even when the run errored — Ok means 'runner completed', FinalState tells you the run's state.");
        Assert.AreEqual(RunState.Errored, result.Data!.FinalState);
        Assert.AreEqual(1, runSvc.ErrorCalls);
        Assert.AreEqual(0, runSvc.CompleteCalls);
        // s1 recorded Failed (one adapter errored), s2 recorded Skipped.
        CollectionAssert.AreEqual(
            new[] { ("s1", RunStepState.Failed), ("s2", RunStepState.Skipped) },
            runSvc.StepOutcomes.Select(s => (s.StepId, s.State)).ToArray());
        // Cleanup ran on both adapters despite the error.
        CollectionAssert.Contains(ok.Calls, "CleanupAsync");
        CollectionAssert.Contains(bad.Calls, "CleanupAsync");
    }

    [TestMethod]
    public async Task Execute_StartAsyncFails_RunnerSurfaceTheError_WithoutTouchingAdapters()
    {
        var runSvc = new StubRunService { StartShouldFail = true };
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s", "run", null)]);

        var result = await runner.ExecuteAsync("run-x", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(0, adapter.Calls.Count, "No adapter method may be invoked when StartAsync fails.");
    }

    [TestMethod]
    public async Task Execute_AdapterMissingFromRegistry_FailsBeforeStart()
    {
        var runSvc = new StubRunService();
        var registry = new ToolAdapterRegistry([new NoopAdapter()]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["unknown"], steps: [("s", "run", null)]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
        Assert.AreEqual(0, runSvc.StartCalls, "Start must not be called when adapter resolution fails.");
    }

    [TestMethod]
    public async Task Execute_ManualSideToolAbsentFromRegistry_StillRuns()
    {
        var runSvc = new StubRunService();
        var hostAdapter = new RecordingAdapter("noop-host");
        var registry = new ToolAdapterRegistry([hostAdapter]);  // procdump-manual deliberately NOT registered
        var runner = new ResearchAdapterRunner(runSvc, registry);

        ResolvedProfile profile = BuildProfile(
            tools: [("noop-host", "host"), ("procdump-manual", "manual")],
            steps: [("s1", "run", "noop-host"), ("handoff", "manual", "procdump-manual")]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Completed, result.Data!.FinalState);
        CollectionAssert.AreEqual(
            new[] { ("s1", RunStepState.Succeeded), ("handoff", RunStepState.Succeeded) },
            runSvc.StepOutcomes.Select(s => (s.StepId, s.State)).ToArray());
        // The host adapter ran; procdump-manual was never resolved and its methods never called.
        CollectionAssert.Contains(hostAdapter.Calls, "RunAsync");
    }

    [TestMethod]
    public async Task Execute_ExecutableStepTargetsManualSideTool_FailsBeforeStart()
    {
        var runSvc = new StubRunService();
        var registry = new ToolAdapterRegistry([new NoopAdapter()]);
        var runner = new ResearchAdapterRunner(runSvc, registry);

        // 'manual-tool' declared manual-side but a type=run step targets it — invalid.
        ResolvedProfile profile = BuildProfile(
            tools: [("manual-tool", "manual")],
            steps: [("bad", "run", "manual-tool")]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "adapter.runner.step.manualAdapterInExecutable");
        Assert.AreEqual(0, runSvc.StartCalls, "Start must not be called when a step targets a manual-side tool.");
    }

    [TestMethod]
    public async Task Execute_ProvisionAndResetSteps_AreSkippedWithLabLevelNote()
    {
        var runSvc = new StubRunService();
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop"],
            steps: [("provision", "provision", null), ("reset", "reset", null)]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.AreEqual(RunState.Completed, result.Data!.FinalState);
        foreach (RunStepOutcome step in runSvc.StepOutcomes)
        {
            Assert.AreEqual(RunStepState.Skipped, step.State);
            Assert.AreEqual("adapter.runner.step.labLevel", step.ErrorCode);
        }
    }

    [TestMethod]
    public async Task Execute_ManualStep_IsRecordedSucceededWithoutInvokingAdapter()
    {
        var runSvc = new StubRunService();
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop"],
            steps: [("manual-step", "manual", null)]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.AreEqual(1, runSvc.StepOutcomes.Count);
        Assert.AreEqual(RunStepState.Succeeded, runSvc.StepOutcomes[0].State);
        // Manual steps do NOT invoke adapter phases (other than the implicit cleanup pass).
        Assert.IsFalse(adapter.Calls.Any(c => c is "PreflightAsync" or "RunAsync" or "CollectAsync" or "SanitizeAsync"));
    }

    [TestMethod]
    public async Task Execute_StepSpecificAdapter_InvokesOnlyThatAdapter()
    {
        var runSvc = new StubRunService();
        var a = new RecordingAdapter("noop-a");
        var b = new RecordingAdapter("noop-b");
        var registry = new ToolAdapterRegistry([a, b]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop-a", "noop-b"],
            steps: [("s", "run", "noop-a")]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        CollectionAssert.Contains(a.Calls, "RunAsync");
        Assert.IsFalse(b.Calls.Contains("RunAsync"), "b.RunAsync must not run when step pins to adapter a.");
        // Cleanup still runs on both — cleanup is per-adapter, not per-step.
        CollectionAssert.Contains(a.Calls, "CleanupAsync");
        CollectionAssert.Contains(b.Calls, "CleanupAsync");
    }

    [TestMethod]
    public async Task Execute_CancellationBetweenSteps_PropagatesOperationCanceled()
    {
        var runSvc = new StubRunService();
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop"],
            steps: [("s1", "run", null), ("s2", "collect", null)]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(
            () => runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, cts.Token));
    }

    [TestMethod]
    [DataRow("during step")]
    [DataRow("between steps")]
    [DataRow("during cleanup")]
    public async Task Execute_CancellationAfterStartPersistsTerminalCompletion(string point)
    {
        var settings = ResearchSettings.Default with { Paths = PathConfig.Default with { Evidence = bundleRoot } };
        var runService = new ResearchRunService(settings);
        var completions = new ResearchCompletionStore(settings);
        using var cancellation = new CancellationTokenSource();
        var adapter = new RecordingAdapter("noop")
        {
            RunGate = () =>
            {
                if (point is "during step" or "between steps") cancellation.Cancel();
                if (point == "during step") cancellation.Token.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            },
            CleanupGate = token =>
            {
                if (point == "during cleanup" && token == cancellation.Token)
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                }
                Assert.IsFalse(token.IsCancellationRequested);
                return Task.CompletedTask;
            },
        };
        var runner = new ResearchAdapterRunner(runService, new ToolAdapterRegistry([adapter]), completions);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("run", "run", null), ("collect", "collect", null)]);
        var planned = (await runService.PlanAsync(profile, "lab")).Data!;
        string owned = Path.Combine(bundleRoot, planned.RunId);
        var input = new AdapterInput("fixture", new Dictionary<string, string>());

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => runner.ExecuteAsync(planned.RunId, profile, input, owned, cancellation.Token));

        Run run = (await runService.GetAsync(planned.RunId)).Data!;
        Assert.AreEqual(RunState.Cancelled, run.State);
        Assert.IsNotNull(run.StartedAtUtc);
        Assert.IsNotNull(run.FinishedAtUtc);
        var saved = await completions.GetAsync(planned.RunId);
        Assert.IsTrue(saved.Success, saved.Error);
        Assert.AreEqual(RunState.Cancelled, saved.Data!.FinalState);
        Assert.IsTrue(saved.Data.AdapterRecords.Single().PhaseRecords.Any(r => r.Phase == "cleanup" && r.Succeeded));
        Assert.AreEqual(point == "during cleanup" ? 2 : 1, adapter.Calls.Count(n => n == "CleanupAsync"));
        var retry = await runner.ExecuteAsync(planned.RunId, profile, input, owned, CancellationToken.None);
        Assert.IsFalse(retry.Success);
        StringAssert.Contains(retry.Error!, "Cancelled");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Execute_CleanupBudgetTimeoutStillPersistsCancelledCompletion(bool cancelInCleanup)
    {
        var settings = ResearchSettings.Default with { Paths = PathConfig.Default with { Evidence = bundleRoot } };
        var runService = new ResearchRunService(settings);
        var completions = new ResearchCompletionStore(settings);
        using var cancellation = new CancellationTokenSource();
        var enteredCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new RecordingAdapter("noop")
        {
            RunGate = () =>
            {
                if (!cancelInCleanup)
                {
                    cancellation.Cancel();
                    cancellation.Token.ThrowIfCancellationRequested();
                }
                return Task.CompletedTask;
            },
            CleanupGate = _ =>
            {
                enteredCleanup.TrySetResult();
                return releaseCleanup.Task;
            },
        };
        var runner = new ResearchAdapterRunner(runService, new ToolAdapterRegistry([adapter]), completions,
            TimeSpan.FromMilliseconds(100));
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("run", "run", null)]);
        var planned = (await runService.PlanAsync(profile, "lab")).Data!;

        try
        {
            var execution = runner.ExecuteAsync(planned.RunId, profile,
                new AdapterInput("fixture", new Dictionary<string, string>()), Path.Combine(bundleRoot, planned.RunId), cancellation.Token);
            await enteredCleanup.Task.WaitAsync(TimeSpan.FromSeconds(5));
            if (cancelInCleanup) cancellation.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => execution.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(1, adapter.Calls.Count(n => n == "CleanupAsync"));

            Assert.AreEqual(RunState.Cancelled, (await runService.GetAsync(planned.RunId)).Data!.State);
            var saved = await completions.GetAsync(planned.RunId);
            Assert.IsTrue(saved.Success, saved.Error);
            var cleanup = saved.Data!.AdapterRecords.Single().PhaseRecords.Single(r => r.Phase == "cleanup");
            Assert.IsFalse(cleanup.Succeeded);
            Assert.AreEqual("adapter.runner.cleanup.timeout", cleanup.ErrorCode);
        }
        finally
        {
            releaseCleanup.TrySetResult();
        }
    }

    [TestMethod]
    public async Task Execute_SeparateCancelRequestStillPersistsCancelledCompletion()
    {
        var settings = ResearchSettings.Default with { Paths = PathConfig.Default with { Evidence = bundleRoot } };
        var runService = new ResearchRunService(settings);
        var completions = new ResearchCompletionStore(settings);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new RecordingAdapter("noop") { RunGate = () => { entered.TrySetResult(); return release.Task; } };
        var runner = new ResearchAdapterRunner(runService, new ToolAdapterRegistry([adapter]), completions);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("run", "run", null)]);
        var planned = (await runService.PlanAsync(profile, "lab")).Data!;
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var execution = runner.ExecuteAsync(planned.RunId, profile, new AdapterInput("fixture", new Dictionary<string, string>()),
            Path.Combine(bundleRoot, planned.RunId), budget.Token);
        try
        {
            await entered.Task.WaitAsync(budget.Token);
            Assert.IsTrue((await runService.CancelAsync(planned.RunId, "requested", budget.Token)).Success);
        }
        finally
        {
            release.TrySetResult();
        }

        var result = await execution.WaitAsync(budget.Token);
        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Cancelled, result.Data!.FinalState);
        Assert.AreEqual(RunState.Cancelled, (await completions.GetAsync(planned.RunId)).Data!.FinalState);
    }

    [TestMethod]
    public async Task Execute_CancelledBeforeStartLeavesPlanAndCompletionUntouched()
    {
        var settings = ResearchSettings.Default with { Paths = PathConfig.Default with { Evidence = bundleRoot } };
        var runService = new ResearchRunService(settings);
        var completions = new ResearchCompletionStore(settings);
        var adapter = new RecordingAdapter("noop");
        var runner = new ResearchAdapterRunner(runService, new ToolAdapterRegistry([adapter]), completions);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("run", "run", null)]);
        var planned = (await runService.PlanAsync(profile, "lab")).Data!;

        await Assert.ThrowsAsync<OperationCanceledException>(() => runner.ExecuteAsync(planned.RunId, profile,
            new AdapterInput("fixture", new Dictionary<string, string>()), Path.Combine(bundleRoot, planned.RunId), new CancellationToken(true)));

        Assert.AreEqual(RunState.Planned, (await runService.GetAsync(planned.RunId)).Data!.State);
        Assert.AreEqual(ApiErrorKind.NotFound, (await completions.GetAsync(planned.RunId)).ErrorKind);
        Assert.IsEmpty(adapter.Calls);
    }

    [TestMethod]
    public async Task Execute_CreatesAdapterStagingSubdirPerAdapter()
    {
        var runSvc = new StubRunService();
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s", "run", null)]);

        await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        string expected = Path.Combine(bundleRoot, "artifacts", "noop");
        Assert.IsTrue(Directory.Exists(expected), $"Expected per-adapter staging dir at '{expected}'.");
    }

    [TestMethod]
    public async Task Execute_AdapterOutputFlowsFromRun_IntoCollect()
    {
        var runSvc = new StubRunService();
        var producer = new RecordingAdapter("producer")
        {
            RunOutput = new AdapterOutput(
                [new CollectedArtifact("foo.bin", new string('a', 64), 1, DateTimeOffset.UtcNow, null)],
                new Dictionary<string, string> { ["from"] = "run" }),
        };
        var registry = new ToolAdapterRegistry([producer]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["producer"],
            steps: [("r", "run", null), ("c", "collect", null)]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        // The collect phase saw the run phase's output as its input.
        Assert.IsNotNull(producer.CollectInput);
        Assert.AreEqual("run", producer.CollectInput!.Metadata["from"]);
    }

    [TestMethod]
    public async Task Execute_UnknownStepType_RecordsFailedAndErroredsTheRun()
    {
        var runSvc = new StubRunService();
        var adapter = new RecordingAdapter("noop");
        var registry = new ToolAdapterRegistry([adapter]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(
            tools: ["noop"],
            steps: [("s", "frobnicate", null)]);

        var result = await runner.ExecuteAsync("r", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success);
        Assert.AreEqual(RunState.Errored, result.Data!.FinalState);
        Assert.AreEqual(RunStepState.Failed, runSvc.StepOutcomes[0].State);
        Assert.AreEqual("adapter.runner.step.typeUnknown", runSvc.StepOutcomes[0].ErrorCode);
    }

    [TestMethod]
    public async Task Execute_ProfileIdMismatch_FailsBeforeStart()
    {
        var runSvc = new StubRunService { GetReturnsProfileId = "other-profile" };
        var registry = new ToolAdapterRegistry([new NoopAdapter()]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s", "run", null)]);

        var result = await runner.ExecuteAsync("run-1", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "adapter.runner.profile.mismatchId");
        Assert.AreEqual(0, runSvc.StartCalls, "Start must not be called when profile id does not match the run.");
    }

    [TestMethod]
    public async Task Execute_ProfileSha256Mismatch_FailsBeforeStart()
    {
        var runSvc = new StubRunService { GetReturnsProfileSha256 = new string('b', 64) };
        var registry = new ToolAdapterRegistry([new NoopAdapter()]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s", "run", null)]);

        var result = await runner.ExecuteAsync("run-1", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error!, "adapter.runner.profile.mismatchHash");
        Assert.AreEqual(0, runSvc.StartCalls, "Start must not be called when the resolved profile sha256 does not match the run.");
    }

    [TestMethod]
    public async Task Execute_AlreadyRunning_SkipsStartAsyncAndProceeds()
    {
        var runSvc = new StubRunService { GetReturnsState = RunState.Running };
        var a = new RecordingAdapter("noop-a");
        var registry = new ToolAdapterRegistry([a]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop-a"], steps: [("s1", "run", null)]);

        var result = await runner.ExecuteAsync("run-1", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Completed, result.Data!.FinalState);
        Assert.AreEqual(0, runSvc.StartCalls,
            "When the run is already Running (caller used research_run_start separately), the runner must not re-call StartAsync.");
        CollectionAssert.Contains(a.Calls, "RunAsync");
    }

    [TestMethod]
    public async Task Execute_ConcurrentAttempts_OnlyOneSucceeds_SecondRefusedBeforeAdapters()
    {
        var runSvc = new StubRunService { GetReturnsState = RunState.Running };
        var gate = new TaskCompletionSource();
        var slow = new RecordingAdapter("noop") { RunGate = () => gate.Task };
        var registry = new ToolAdapterRegistry([slow]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s1", "run", null)]);
        AdapterInput input = new("x", new Dictionary<string, string>());
        string isolatedRunId = Guid.NewGuid().ToString("N");

        Task<ApiResponse<ResearchRunCompletion>> t1 = Task.Run(() =>
            runner.ExecuteAsync(isolatedRunId, profile, input, bundleRoot, CancellationToken.None));
        // Spin until the first task has entered RunAsync and is parked at the gate.
        for (int i = 0; i < 200 && !slow.Calls.Contains("RunAsync"); i++)
            await Task.Delay(10);
        Assert.IsTrue(slow.Calls.Contains("RunAsync"), "Primary call did not enter RunAsync in time.");
        Task<ApiResponse<ResearchRunCompletion>> t2 = runner.ExecuteAsync(isolatedRunId, profile, input, bundleRoot, CancellationToken.None);

        ApiResponse<ResearchRunCompletion> second = await t2;

        Assert.IsFalse(second.Success, "Concurrent second execution must be refused.");
        Assert.AreEqual(ApiErrorKind.Conflict, second.ErrorKind);
        StringAssert.Contains(second.Error!, "adapter.runner.exclusivity");
        Assert.AreEqual(1, slow.Calls.Count(c => c == "RunAsync"),
            "Second attempt must not invoke the adapter.");

        gate.SetResult();
        ApiResponse<ResearchRunCompletion> first = await t1;
        Assert.IsTrue(first.Success, first.Error);
    }

    [TestMethod]
    [DataRow(RunState.Completed)]
    [DataRow(RunState.Errored)]
    [DataRow(RunState.Cancelled)]
    public async Task Execute_TerminalState_FailsBeforeStart(RunState terminal)
    {
        var runSvc = new StubRunService { GetReturnsState = terminal };
        var registry = new ToolAdapterRegistry([new NoopAdapter()]);
        var runner = new ResearchAdapterRunner(runSvc, registry);
        ResolvedProfile profile = BuildProfile(tools: ["noop"], steps: [("s", "run", null)]);

        var result = await runner.ExecuteAsync("run-1", profile, new AdapterInput("x", new Dictionary<string, string>()), bundleRoot, CancellationToken.None);

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.InvalidState, result.ErrorKind);
        StringAssert.Contains(result.Error!, "adapter.runner.start.terminalState");
        Assert.AreEqual(0, runSvc.StartCalls, "Start must not be called when the run is in a terminal state.");
    }

    private static ResolvedProfile BuildProfile(IReadOnlyList<string> tools, IReadOnlyList<(string Id, string Type, string? Adapter)> steps)
    {
        List<(string Adapter, string Side)> paired = [];
        foreach (string id in tools) paired.Add((id, "host"));
        return BuildProfile(paired, steps);
    }

    private static ResolvedProfile BuildProfile(IReadOnlyList<(string Adapter, string Side)> tools, IReadOnlyList<(string Id, string Type, string? Adapter)> steps)
    {
        List<ProfileTool> toolList = [];
        foreach (var (adapter, side) in tools)
            toolList.Add(new ProfileTool { Adapter = adapter, Version = "1.0.0", Side = side });
        List<ProfileStep> stepList = [];
        foreach (var (id, type, adapter) in steps)
            stepList.Add(new ProfileStep { Id = id, Type = type, Adapter = adapter });
        Profile p = new()
        {
            SchemaVersion = "0.1.0",
            Id = "runner-fixture",
            Revision = 1,
            Name = "Runner Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false,
                Usb = false,
                HostMounts = [],
                Passthrough = [],
                EnhancedSession = false,
            },
            Confirmations = [],
            Tools = toolList,
            Steps = stepList,
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(p, Sha256: new string('a', 64), ExtendsChain: [p.Id]);
    }

    private sealed class StubRunService : IResearchRunService
    {
        public int StartCalls { get; private set; }
        public int CompleteCalls { get; private set; }
        public int ErrorCalls { get; private set; }
        public bool StartShouldFail { get; set; }
        public RunState GetReturnsState { get; set; } = RunState.Planned;
        public string GetReturnsProfileId { get; set; } = "runner-fixture";
        public string GetReturnsProfileSha256 { get; set; } = new string('a', 64);
        public List<RunStepOutcome> StepOutcomes { get; } = [];

        public Task<ApiResponse<Run>> StartAsync(string runId, CancellationToken cancellationToken = default)
        {
            StartCalls++;
            if (StartShouldFail)
                return Task.FromResult(ApiResponse<Run>.Fail("run.start.failed", kind: ApiErrorKind.InvalidState));
            return Task.FromResult(ApiResponse<Run>.Ok(BuildRun()));
        }

        public Task<ApiResponse<Run>> RecordStepAsync(string runId, RunStepOutcome outcome, CancellationToken cancellationToken = default)
        {
            StepOutcomes.Add(outcome);
            return Task.FromResult(ApiResponse<Run>.Ok(BuildRun()));
        }

        public Task<ApiResponse<Run>> CompleteAsync(string runId, CancellationToken cancellationToken = default)
        {
            CompleteCalls++;
            return Task.FromResult(ApiResponse<Run>.Ok(BuildRun()));
        }

        public Task<ApiResponse<Run>> ErrorAsync(string runId, string errorCode, string errorMessage, CancellationToken cancellationToken = default)
        {
            ErrorCalls++;
            return Task.FromResult(ApiResponse<Run>.Ok(BuildRun()));
        }

        public Task<ApiResponse<Run>> PlanAsync(ResolvedProfile resolved, string labId, IReadOnlyList<ProfileValidationFinding>? findings = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException("PlanAsync not exercised in runner tests.");
        public Task<ApiResponse<Run>> GetAsync(string runId, CancellationToken cancellationToken = default)
            => Task.FromResult(ApiResponse<Run>.Ok(BuildRun() with
            {
                State = GetReturnsState,
                ProfileId = GetReturnsProfileId,
                ResolvedProfileSha256 = GetReturnsProfileSha256,
            }));
        public IReadOnlyList<string> ListRunIds() => [];
        public Task<ApiResponse<Run>> AddConfirmationAsync(string runId, string key, string? acknowledgedBy = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException("AddConfirmationAsync not exercised in runner tests.");
        public Task<ApiResponse<Run>> AcknowledgeWarningAsync(string runId, string code, string reason, string? acknowledgedBy = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException("AcknowledgeWarningAsync not exercised in runner tests.");
        public Task<ApiResponse<Run>> CancelAsync(string runId, string? reason = null, CancellationToken cancellationToken = default)
            => throw new NotImplementedException("CancelAsync not exercised in runner tests.");

        private static Run BuildRun() => new(
            RunId: "r",
            ProfileId: "runner-fixture",
            ResolvedProfileSha256: new string('a', 64),
            LabId: "lab",
            CreatedAtUtc: DateTime.UtcNow,
            StartedAtUtc: null,
            FinishedAtUtc: null,
            State: RunState.Running,
            TerminalReason: null,
            RequiredConfirmations: [],
            Findings: [],
            Confirmations: [],
            Steps: [],
            EvidencePaths: []);
    }

    private sealed class RecordingAdapter : IToolAdapter
    {
        public RecordingAdapter(string id)
        {
            Metadata = new ToolMetadata(
                Id: id, DisplayName: id, Version: "1.0.0", Side: "host",
                License: null, Verification: null, Capabilities: []);
        }

        public ToolMetadata Metadata { get; }
        public List<string> Calls { get; } = [];
        public bool FailRun { get; set; }
        public AdapterOutput? RunOutput { get; set; }
        public AdapterOutput? CollectInput { get; private set; }
        public Func<Task>? RunGate { get; set; }
        public Func<CancellationToken, Task>? CleanupGate { get; set; }

        public Task<ApiResponse<AdapterPreflightResult>> PreflightAsync(AdapterInput input, CancellationToken cancellationToken)
        {
            Calls.Add(nameof(PreflightAsync));
            return Task.FromResult(ApiResponse<AdapterPreflightResult>.Ok(new AdapterPreflightResult(true, [])));
        }

        public async Task<ApiResponse<AdapterOutput>> RunAsync(AdapterInput input, string runDir, CancellationToken cancellationToken)
        {
            Calls.Add(nameof(RunAsync));
            if (RunGate is not null) await RunGate().ConfigureAwait(false);
            if (FailRun)
                return ApiResponse<AdapterOutput>.Fail("adapter.fixture.run.failed", kind: ApiErrorKind.OperationFailed);
            return ApiResponse<AdapterOutput>.Ok(RunOutput ?? AdapterOutput.Empty);
        }

        public Task<ApiResponse<AdapterOutput>> CollectAsync(AdapterOutput runOutput, string runDir, CancellationToken cancellationToken)
        {
            Calls.Add(nameof(CollectAsync));
            CollectInput = runOutput;
            return Task.FromResult(ApiResponse<AdapterOutput>.Ok(runOutput));
        }

        public Task<ApiResponse<AdapterOutput>> SanitizeAsync(AdapterOutput artifacts, string runDir, CancellationToken cancellationToken)
        {
            Calls.Add(nameof(SanitizeAsync));
            return Task.FromResult(ApiResponse<AdapterOutput>.Ok(artifacts));
        }

        public async Task<ApiResponse> CleanupAsync(string runDir, CancellationToken cancellationToken)
        {
            Calls.Add(nameof(CleanupAsync));
            if (CleanupGate is not null) await CleanupGate(cancellationToken).ConfigureAwait(false);
            return ApiResponse.Ok();
        }
    }
}
