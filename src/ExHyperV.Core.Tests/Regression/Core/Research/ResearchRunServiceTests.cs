using System;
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
/// Run lifecycle: plan → confirm → start → record steps → complete / cancel / error.
/// Each test runs in its own temp evidence root; teardown removes it.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchRunServiceTests
{
    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-RunTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workspaceRoot);
        settings = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                Workspaces = Path.Combine(workspaceRoot, "labs"),
                Evidence = Path.Combine(workspaceRoot, "evidence"),
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedWorkspace()
    {
        try { Directory.Delete(workspaceRoot, recursive: true); } catch { /* best-effort */ }
    }

    [TestMethod]
    public async Task Plan_CreatesManifestFile_WithPlannedState_AndPendingSteps()
    {
        ResearchRunService service = new(settings);
        ResolvedProfile resolved = BuildResolvedProfile();

        ApiResponse<Run> planned = await service.PlanAsync(resolved, labId: "lab-a");

        Assert.IsTrue(planned.Success, planned.Error);
        Run run = planned.Data!;
        Assert.AreEqual(RunState.Planned, run.State);
        Assert.AreEqual("lab-a", run.LabId);
        Assert.AreEqual(resolved.Profile.Id, run.ProfileId);
        Assert.AreEqual(resolved.Sha256, run.ResolvedProfileSha256);
        Assert.AreEqual(1, run.Steps.Count);
        Assert.AreEqual(RunStepState.Pending, run.Steps[0].State);
        CollectionAssert.AreEqual(new[] { "start", "destroy" }, run.RequiredConfirmations.ToArray());

        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");
        Assert.IsTrue(File.Exists(manifest), $"Expected manifest at {manifest}.");
    }

    [TestMethod]
    public async Task RunId_IsUuidV7_And_SortsByCreationTime()
    {
        ResearchRunService service = new(settings);

        ApiResponse<Run> a = await service.PlanAsync(BuildResolvedProfile("a"), "lab-x");
        await Task.Delay(5); // nudge timestamps apart
        ApiResponse<Run> b = await service.PlanAsync(BuildResolvedProfile("b"), "lab-x");

        Assert.IsTrue(a.Success && b.Success);
        Assert.IsTrue(string.CompareOrdinal(a.Data!.RunId, b.Data!.RunId) < 0,
            "UUIDv7 strings must sort lexicographically in creation order.");
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task RunWrite_InterruptedSerializationPreservesPriorBytes(bool cancel)
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");
        byte[] before = await File.ReadAllBytesAsync(manifest);
        using var cancellation = new CancellationTokenSource();
        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            if (!cancel) throw new IOException("simulated partial write");
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
        });

        if (cancel)
            await Assert.ThrowsAsync<OperationCanceledException>(
                () => service.AddConfirmationAsync(run.RunId, "start", cancellationToken: cancellation.Token));
        else
            StringAssert.Contains((await service.AddConfirmationAsync(run.RunId, "start")).Error, "run.manifest.writeFailed");

        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(manifest));
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(Path.GetDirectoryName(manifest)!));
        Assert.IsTrue((await service.GetAsync(run.RunId)).Success);
    }

    [TestMethod]
    public async Task RunWrite_FailedReplacementPreservesManifestAndRemovesStaging()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows sharing semantics are required.");
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string directory = Path.Combine(settings.Paths.Evidence, run.RunId);
        string manifest = Path.Combine(directory, "run.json");
        byte[] before = await File.ReadAllBytesAsync(manifest);
        using var readLease = new FileStream(manifest, FileMode.Open, FileAccess.Read, FileShare.Read);

        var result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.AccessDenied, result.ErrorKind);
        StringAssert.Contains(result.Error, "run.manifest.accessDenied");
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(manifest));
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(directory));
    }

    [TestMethod]
    public async Task RunWrite_SuccessPublishesToSameManifestAndUpdatesWriteTime()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string directory = Path.Combine(settings.Paths.Evidence, run.RunId);
        string manifest = Path.Combine(directory, "run.json");
        DateTime priorTime = DateTime.UtcNow.AddMinutes(-5);
        File.SetLastWriteTimeUtc(manifest, priorTime);

        var result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(File.GetLastWriteTimeUtc(manifest) > priorTime);
        Assert.AreEqual("start", (await service.GetAsync(run.RunId)).Data!.Confirmations.Single().Key);
        CollectionAssert.AreEqual(new[] { manifest }, Directory.GetFileSystemEntries(directory));
    }

    [TestMethod]
    public async Task RunWrite_ReadDuringStagingSeesPreviousSnapshot()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, value, token) =>
        {
            writing.TrySetResult();
            await release.Task.WaitAsync(token);
            await JsonSerializer.SerializeAsync(stream, value, RunJsonContext.Default.Run, token);
        });
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var mutation = service.AddConfirmationAsync(run.RunId, "start", cancellationToken: budget.Token);
        try
        {
            await writing.Task.WaitAsync(budget.Token);
            var snapshot = await service.GetAsync(run.RunId, budget.Token);
            Assert.IsTrue(snapshot.Success, snapshot.Error);
            Assert.IsEmpty(snapshot.Data!.Confirmations);
        }
        finally
        {
            release.TrySetResult();
            await mutation;
        }

        Assert.IsTrue(mutation.Result.Success, mutation.Result.Error);
        Assert.AreEqual("start", (await service.GetAsync(run.RunId)).Data!.Confirmations.Single().Key);
    }

    [TestMethod]
    public async Task ConcurrentConfirmationsBothPersistAcrossServiceInstances()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        await OverlapUpdates(
            (service, token) => service.AddConfirmationAsync(run.RunId, "start", cancellationToken: token),
            (service, token) => service.AddConfirmationAsync(run.RunId, "destroy", cancellationToken: token));

        var loaded = await baseline.GetAsync(run.RunId);
        CollectionAssert.AreEquivalent(new[] { "start", "destroy" }, loaded.Data!.Confirmations.Select(c => c.Key).ToArray());
    }

    [TestMethod]
    public async Task ConcurrentStartThenCancelRetainsStartedAndFinishedTimes()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        await baseline.AddConfirmationAsync(run.RunId, "start");
        await baseline.AddConfirmationAsync(run.RunId, "destroy");

        await OverlapUpdates(
            (service, token) => service.StartAsync(run.RunId, token),
            (service, token) => service.CancelAsync(run.RunId, "requested", token));

        var loaded = (await baseline.GetAsync(run.RunId)).Data!;
        Assert.AreEqual(RunState.Cancelled, loaded.State);
        Assert.IsNotNull(loaded.StartedAtUtc);
        Assert.IsNotNull(loaded.FinishedAtUtc);
        Assert.AreEqual("requested", loaded.TerminalReason);
    }

    [TestMethod]
    public async Task ConcurrentRunningStepOutcomesBothPersist()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        await baseline.AddConfirmationAsync(run.RunId, "start");
        await baseline.AddConfirmationAsync(run.RunId, "destroy");
        Assert.IsTrue((await baseline.StartAsync(run.RunId)).Success);

        await OverlapUpdates(
            (service, token) => service.RecordStepAsync(run.RunId, new("overlap-a", RunStepState.Succeeded), token),
            (service, token) => service.RecordStepAsync(run.RunId, new("overlap-b", RunStepState.Succeeded), token));

        var loaded = (await baseline.GetAsync(run.RunId)).Data!;
        CollectionAssert.AreEquivalent(new[] { "overlap-a", "overlap-b" }, loaded.Steps
            .Where(step => step.State == RunStepState.Succeeded).Select(step => step.StepId).ToArray());
    }

    [TestMethod]
    public async Task RunTransaction_TimeoutCancellationAndWriteFailureDoNotLeakLease()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        var reachedWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var failing = new ResearchRunService(settings, ResearchPathProbe.Instance, async (_, _, token) =>
        {
            reachedWrite.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InvalidOperationException("write failure");
        });
        var immediate = new ResearchRunService(settings, ResearchPathProbe.Instance, mutationTimeout: TimeSpan.Zero);

        var first = failing.AddConfirmationAsync(run.RunId, "start", cancellationToken: budget.Token);
        try
        {
            await reachedWrite.Task.WaitAsync(budget.Token);
            var timeout = await immediate.AddConfirmationAsync(run.RunId, "destroy", cancellationToken: budget.Token);
            Assert.IsFalse(timeout.Success);
            StringAssert.Contains(timeout.Error, "run.transaction.timeout");

            using var waiting = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
            var cancelled = baseline.AddConfirmationAsync(run.RunId, "destroy", cancellationToken: waiting.Token);
            waiting.Cancel();
            await Assert.ThrowsAsync<OperationCanceledException>(() => cancelled);

            Run other = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
            Assert.IsTrue((await immediate.AddConfirmationAsync(other.RunId, "start")).Success);
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        }

        Assert.IsTrue((await immediate.AddConfirmationAsync(run.RunId, "destroy")).Success);
        Assert.AreEqual("destroy", (await baseline.GetAsync(run.RunId)).Data!.Confirmations.Single().Key);
    }

    private async Task OverlapUpdates(
        Func<ResearchRunService, CancellationToken, Task<ApiResponse<Run>>> first,
        Func<ResearchRunService, CancellationToken, Task<ApiResponse<Run>>> second)
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var reachedWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var publish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstService = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, value, token) =>
        {
            reachedWrite.TrySetResult();
            await publish.Task.WaitAsync(token);
            await JsonSerializer.SerializeAsync(stream, value, RunJsonContext.Default.Run, token);
        });
        Task<ApiResponse<Run>> a = first(firstService, budget.Token);
        Task<ApiResponse<Run>> b;
        try
        {
            await reachedWrite.Task.WaitAsync(budget.Token);
            b = second(new ResearchRunService(settings), budget.Token);
            // An unprotected second mutation can publish while the first writer is paused.
            await Task.WhenAny(b, Task.Delay(TimeSpan.FromMilliseconds(250), budget.Token));
        }
        finally
        {
            publish.TrySetResult();
            await a;
        }
        foreach (ApiResponse<Run> result in await Task.WhenAll(a, b))
            Assert.IsTrue(result.Success, result.Error);
    }

    [TestMethod]
    public async Task AddConfirmation_IsIdempotent()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "start"); // second call replaces, not duplicates

        Run reloaded = (await service.GetAsync(run.RunId)).Data!;
        Assert.AreEqual(1, reloaded.Confirmations.Count,
            "Confirmations must be keyed by name — a repeated ack updates the timestamp.");
        Assert.AreEqual("start", reloaded.Confirmations[0].Key);
    }

    [TestMethod]
    public async Task Start_FailsWhenRequiredConfirmationsMissing()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        // Only ack "start", not "destroy"
        await service.AddConfirmationAsync(run.RunId, "start");

        ApiResponse<Run> result = await service.StartAsync(run.RunId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.start.missingConfirmations");
        StringAssert.Contains(result.Error!, "destroy");
    }

    [TestMethod]
    public async Task Start_SucceedsWhenAllRequiredConfirmationsAcked()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "destroy");

        ApiResponse<Run> result = await service.StartAsync(run.RunId);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Running, result.Data!.State);
        Assert.IsNotNull(result.Data.StartedAtUtc);
    }

    [TestMethod]
    public async Task RecordStep_ReplacesOutcome_AndPreservesProfileOrder()
    {
        ResearchRunService service = new(settings);
        Run run = await StartedRun(service);

        await service.RecordStepAsync(run.RunId, new RunStepOutcome(
            "s1", RunStepState.Running, StartedAtUtc: DateTime.UtcNow));
        await service.RecordStepAsync(run.RunId, new RunStepOutcome(
            "s1", RunStepState.Succeeded, StartedAtUtc: DateTime.UtcNow, FinishedAtUtc: DateTime.UtcNow));

        Run reloaded = (await service.GetAsync(run.RunId)).Data!;
        Assert.AreEqual(1, reloaded.Steps.Count);
        Assert.AreEqual(RunStepState.Succeeded, reloaded.Steps[0].State,
            "Recording the same stepId twice replaces the earlier outcome, not appends.");
    }

    [TestMethod]
    public async Task Complete_FromRunning_WritesTerminalTimestamp()
    {
        ResearchRunService service = new(settings);
        Run run = await StartedRun(service);

        ApiResponse<Run> result = await service.CompleteAsync(run.RunId);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Completed, result.Data!.State);
        Assert.IsNotNull(result.Data.FinishedAtUtc);
    }

    [TestMethod]
    public async Task Complete_FromPlanned_FailsWrongState()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        ApiResponse<Run> result = await service.CompleteAsync(run.RunId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.complete.wrongState");
    }

    [TestMethod]
    public async Task Cancel_RecordsReason_FromPlannedOrRunning()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        ApiResponse<Run> result = await service.CancelAsync(run.RunId, "user requested");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Cancelled, result.Data!.State);
        Assert.AreEqual("user requested", result.Data.TerminalReason);
    }

    [TestMethod]
    public async Task Cancel_FromTerminal_Fails()
    {
        ResearchRunService service = new(settings);
        Run run = await StartedRun(service);
        await service.CompleteAsync(run.RunId);

        ApiResponse<Run> result = await service.CancelAsync(run.RunId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.cancel.terminal");
    }

    [TestMethod]
    public async Task Error_FromRunning_WritesCodeAndMessage()
    {
        ResearchRunService service = new(settings);
        Run run = await StartedRun(service);

        ApiResponse<Run> result = await service.ErrorAsync(run.RunId, "lab.boot.timeout", "VM did not boot within 300s");

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Errored, result.Data!.State);
        StringAssert.Contains(result.Data.TerminalReason!, "lab.boot.timeout");
        StringAssert.Contains(result.Data.TerminalReason!, "VM did not boot");
    }

    [TestMethod]
    public async Task Get_UnknownRunId_FailsNotFound()
    {
        ResearchRunService service = new(settings);

        ApiResponse<Run> result = await service.GetAsync("bogus-id");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task ListRunIds_ReturnsPersistedRuns_InSortOrder()
    {
        ResearchRunService service = new(settings);
        Run a = (await service.PlanAsync(BuildResolvedProfile("a"), "lab")).Data!;
        await Task.Delay(5);
        Run b = (await service.PlanAsync(BuildResolvedProfile("b"), "lab")).Data!;

        var ids = service.ListRunIds().ToArray();

        Assert.AreEqual(2, ids.Length);
        Assert.AreEqual(a.RunId, ids[0]);
        Assert.AreEqual(b.RunId, ids[1]);
    }

    [TestMethod]
    public async Task AddConfirmation_InRunning_Fails()
    {
        ResearchRunService service = new(settings);
        Run run = await StartedRun(service);

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "extra");

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.confirmation.wrongState");
    }

    [TestMethod]
    public async Task Plan_WithFindings_SnapshotsThemOnRun()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.resources.memory.tight", "$.resources.memoryMiB", "Memory margin thin.", ValidationSeverity.Warning),
            new("probe.checkpoints.available", "$.host", "Checkpoints available.", ValidationSeverity.Preference),
        ];

        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;

        Assert.AreEqual(2, run.Findings.Count);
        CollectionAssert.AreEquivalent(
            new[] { "probe.resources.memory.tight", "probe.checkpoints.available" },
            run.Findings.Select(f => f.Code).ToArray());
    }

    [TestMethod]
    public async Task Start_WithUnackedWarning_IsBlocked()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.resources.memory.tight", "$.resources.memoryMiB", "Memory margin thin.", ValidationSeverity.Warning),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;
        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "destroy");

        ApiResponse<Run> result = await service.StartAsync(run.RunId);

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.start.missingWarningAcks");
        StringAssert.Contains(result.Error!, "probe.resources.memory.tight");
    }

    [TestMethod]
    public async Task Start_AfterWarningAcked_Succeeds()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.resources.memory.tight", "$.resources.memoryMiB", "Memory margin thin.", ValidationSeverity.Warning),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;
        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "destroy");
        await service.AcknowledgeWarningAsync(run.RunId, "probe.resources.memory.tight",
            reason: "Enough headroom for the Windows triage workload; researcher accepts the margin.");

        ApiResponse<Run> result = await service.StartAsync(run.RunId);

        Assert.IsTrue(result.Success, result.Error);
        Assert.AreEqual(RunState.Running, result.Data!.State);

        RunConfirmation ack = result.Data.Confirmations.Single(c => c.Severity == ValidationSeverity.Warning);
        Assert.AreEqual("probe.resources.memory.tight", ack.Key);
        StringAssert.Contains(ack.Reason!, "researcher accepts");
    }

    [TestMethod]
    public async Task AcknowledgeWarning_WithoutReason_Fails()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.resources.memory.tight", "$.resources.memoryMiB", "Memory margin thin.", ValidationSeverity.Warning),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;

        ApiResponse<Run> result = await service.AcknowledgeWarningAsync(run.RunId, "probe.resources.memory.tight", reason: "");

        Assert.IsFalse(result.Success);
        StringAssert.StartsWith(result.Error!, "run.warning.reason.required");
    }

    [TestMethod]
    public async Task AcknowledgeWarning_UnknownCode_FailsNotFound()
    {
        ResearchRunService service = new(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        ApiResponse<Run> result = await service.AcknowledgeWarningAsync(run.RunId, "nonexistent.code", reason: "why not");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task AcknowledgeWarning_NonWarningFinding_FailsNotFound()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.checkpoints.available", "$.host", "Checkpoints available.", ValidationSeverity.Preference),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;

        ApiResponse<Run> result = await service.AcknowledgeWarningAsync(run.RunId, "probe.checkpoints.available", reason: "ok");

        Assert.IsFalse(result.Success, "Preference-severity findings must not be ack'able as warnings.");
        Assert.AreEqual(ApiErrorKind.NotFound, result.ErrorKind);
    }

    [TestMethod]
    public async Task AcknowledgeWarning_IsIdempotent_ReplacingPriorEntry()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.resources.memory.tight", "$.resources.memoryMiB", "Memory margin thin.", ValidationSeverity.Warning),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;

        await service.AcknowledgeWarningAsync(run.RunId, "probe.resources.memory.tight", reason: "first");
        Run updated = (await service.AcknowledgeWarningAsync(run.RunId, "probe.resources.memory.tight", reason: "second")).Data!;

        RunConfirmation ack = updated.Confirmations.Single(c => c.Key == "probe.resources.memory.tight");
        Assert.AreEqual("second", ack.Reason);
        Assert.AreEqual(1, updated.Confirmations.Count(c => c.Key == "probe.resources.memory.tight"));
    }

    [TestMethod]
    public async Task Start_WithOnlyPreferenceFindings_Succeeds_WithoutAcks()
    {
        ResearchRunService service = new(settings);
        ProfileValidationFinding[] findings =
        [
            new("probe.checkpoints.available", "$.host", "Checkpoints available.", ValidationSeverity.Preference),
        ];
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab", findings)).Data!;
        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "destroy");

        ApiResponse<Run> result = await service.StartAsync(run.RunId);

        Assert.IsTrue(result.Success, "Preference findings never require acks.");
    }

    private async Task<Run> StartedRun(ResearchRunService service)
    {
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        await service.AddConfirmationAsync(run.RunId, "start");
        await service.AddConfirmationAsync(run.RunId, "destroy");
        return (await service.StartAsync(run.RunId)).Data!;
    }

    private static ResolvedProfile BuildResolvedProfile(string idSuffix = "")
    {
        string id = string.IsNullOrEmpty(idSuffix) ? "run-fixture" : $"run-fixture-{idSuffix}";
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = id,
            Revision = 1,
            Name = "Run Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage
            {
                Id = "img-x",
                Version = "1.0.0",
                Sha256 = new string('0', 64),
            },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 4096, DiskGiB = 40 },
            Integration = new ProfileIntegration
            {
                Clipboard = false,
                Usb = false,
                HostMounts = [],
                Passthrough = [],
                EnhancedSession = false,
            },
            Confirmations = ["start", "destroy"],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s1", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
        return new ResolvedProfile(profile, Sha256: new string('a', 64), ExtendsChain: [id]);
    }
}
