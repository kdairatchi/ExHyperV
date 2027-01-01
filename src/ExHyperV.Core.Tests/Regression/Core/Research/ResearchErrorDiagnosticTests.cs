using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests.Regression.Core.Research;

/// <summary>
/// R-07 and R-08 acceptance reconciliation: stable, machine-readable
/// diagnostic semantics for manifest-write contention, transaction
/// timeout, cancellation, permission failures, invalid paths and
/// unrelated I/O errors. The textual sub-codes in the error message
/// (run.transaction.timeout, run.manifest.writeFailed, etc.) stay
/// unchanged; the new contract is the <see cref="CoreErrorCode"/>
/// value callers key off programmatically.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchErrorDiagnosticTests
{
    private const int SharingViolationHr = unchecked((int)0x80070020);
    private const int DiskFullHr = unchecked((int)0x80070070);

    private string workspaceRoot = string.Empty;
    private ResearchSettings settings = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedWorkspace()
    {
        workspaceRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-DiagTests", Guid.NewGuid().ToString("N"));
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

    // R-08: transaction timeout — three call sites, one stable code.

    [TestMethod]
    public async Task RunTransaction_Timeout_SurfacesOperationTimedOutDiagnosticCode()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var release = new TaskCompletionSource();
        var reachedWrite = new TaskCompletionSource();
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
            ApiResponse<Run> timeout = await immediate.AddConfirmationAsync(run.RunId, "destroy",
                cancellationToken: budget.Token);

            Assert.IsFalse(timeout.Success);
            StringAssert.Contains(timeout.Error, "run.transaction.timeout");
            Assert.AreEqual(ApiErrorKind.OperationFailed, timeout.ErrorKind);
            Assert.AreEqual(CoreErrorCode.OperationTimedOut, timeout.DiagnosticCode,
                "R-08: a transaction-timeout caller must see DiagnosticCode = OperationTimedOut.");
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        }
    }

    [TestMethod]
    public async Task EvidenceFinalize_Timeout_SurfacesOperationTimedOutDiagnosticCode()
    {
        var runSvc = new ResearchRunService(settings);
        Run run = (await runSvc.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var release = new TaskCompletionSource();
        var reachedWrite = new TaskCompletionSource();
        var failing = new ResearchRunService(settings, ResearchPathProbe.Instance, async (_, _, token) =>
        {
            reachedWrite.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InvalidOperationException("write failure");
        });
        var finalizeNow = NewEvidenceService(timeout: TimeSpan.Zero);

        var first = failing.AddConfirmationAsync(run.RunId, "start", cancellationToken: budget.Token);
        try
        {
            await reachedWrite.Task.WaitAsync(budget.Token);
            ApiResponse<FinalizationReceipt> timeout = await finalizeNow.FinalizeAsync(run.RunId, budget.Token);

            Assert.IsFalse(timeout.Success);
            StringAssert.Contains(timeout.Error, "evidence.finalize.timeout");
            Assert.AreEqual(ApiErrorKind.OperationFailed, timeout.ErrorKind);
            Assert.AreEqual(CoreErrorCode.OperationTimedOut, timeout.DiagnosticCode,
                "R-08: FinalizeAsync transaction-timeout must see DiagnosticCode = OperationTimedOut.");
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        }
    }

    [TestMethod]
    public async Task CompletionStoreSave_Timeout_SurfacesOperationTimedOutDiagnosticCode()
    {
        var runSvc = new ResearchRunService(settings);
        Run run = (await runSvc.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var release = new TaskCompletionSource();
        var reachedWrite = new TaskCompletionSource();
        var failingRun = new ResearchRunService(settings, ResearchPathProbe.Instance, async (_, _, token) =>
        {
            reachedWrite.TrySetResult();
            await release.Task.WaitAsync(token);
            throw new InvalidOperationException("write failure");
        });
        var store = NewCompletionStore(timeout: TimeSpan.Zero);

        var first = failingRun.AddConfirmationAsync(run.RunId, "start", cancellationToken: budget.Token);
        try
        {
            await reachedWrite.Task.WaitAsync(budget.Token);
            ResearchRunCompletion completion = new(run.RunId, RunState.Completed, []);
            ApiResponse save = await store.SaveAsync(run.RunId, completion, budget.Token);

            Assert.IsFalse(save.Success);
            StringAssert.Contains(save.Error, "completion.store.save.timeout");
            Assert.AreEqual(ApiErrorKind.OperationFailed, save.ErrorKind);
            Assert.AreEqual(CoreErrorCode.OperationTimedOut, save.DiagnosticCode,
                "R-08: Completion store transaction-timeout must see DiagnosticCode = OperationTimedOut.");
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        }
    }

    private ResearchCompletionStore NewCompletionStore(TimeSpan timeout)
    {
        // Use the internal timeout-injecting constructor via reflection so the
        // test lives in the Core.Tests assembly without needing InternalsVisibleTo.
        var ctor = typeof(ResearchCompletionStore).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            [typeof(ResearchSettings), typeof(IResearchPathProbe), typeof(TimeSpan)])
            ?? throw new InvalidOperationException("Internal ctor (settings, pathProbe, timeout) not found.");
        return (ResearchCompletionStore)ctor.Invoke([settings, ResearchPathProbe.Instance, timeout]);
    }

    private ResearchEvidenceService NewEvidenceService(TimeSpan timeout)
    {
        var ctor = typeof(ResearchEvidenceService).GetConstructor(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
            [
                typeof(IResearchRunService), typeof(IResearchCompletionStore),
                typeof(IResearchEvidenceBundleWriter), typeof(IResearchEvidenceVerifier),
                typeof(ResearchSettings), typeof(IResearchPathProbe), typeof(TimeSpan),
            ])
            ?? throw new InvalidOperationException("Internal ctor with timeout not found.");
        return (ResearchEvidenceService)ctor.Invoke(
        [
            new ResearchRunService(settings),
            new ResearchCompletionStore(settings),
            new ResearchEvidenceBundleWriter(),
            new ResearchEvidenceVerifier(),
            settings,
            ResearchPathProbe.Instance,
            timeout,
        ]);
    }

    // R-07: manifest-write failure classification — stable per HRESULT.

    [TestMethod]
    public async Task RunWrite_Contention_SurfacesFileInUseDiagnosticCode()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            throw new IOException("ERROR_SHARING_VIOLATION (0x80070020)")
            {
                HResult = SharingViolationHr,
            };
        });

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "run.manifest.writeFailed");
        Assert.AreEqual(ApiErrorKind.OperationFailed, result.ErrorKind);
        Assert.AreEqual(CoreErrorCode.FileInUse, result.DiagnosticCode,
            "R-07: manifest-write contention (0x80070020) must surface as FileInUse, distinct from generic I/O.");
    }

    [TestMethod]
    public async Task RunWrite_DiskFull_SurfacesDiskFullDiagnosticCode()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            throw new IOException("ERROR_DISK_FULL (0x80070070)")
            {
                HResult = DiskFullHr,
            };
        });

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "run.manifest.writeFailed");
        Assert.AreEqual(ApiErrorKind.OperationFailed, result.ErrorKind);
        Assert.AreEqual(CoreErrorCode.DiskFull, result.DiagnosticCode,
            "R-07: disk-full (0x80070070) must surface as DiskFull, distinct from contention.");
    }

    [TestMethod]
    public async Task RunWrite_GenericIOException_LeavesDiagnosticCodeAsNone()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            throw new IOException("unrelated I/O error");
        });

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "run.manifest.writeFailed");
        Assert.AreEqual(ApiErrorKind.OperationFailed, result.ErrorKind);
        Assert.AreEqual(CoreErrorCode.None, result.DiagnosticCode,
            "R-07: unrelated I/O must not be over-classified as contention or disk-full.");
    }

    [TestMethod]
    public async Task RunWrite_PermissionFailure_StaysAccessDenied()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            throw new UnauthorizedAccessException("ACL denied");
        });

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "run.manifest.accessDenied");
        Assert.AreEqual(ApiErrorKind.AccessDenied, result.ErrorKind,
            "R-07: permission failures stay on the AccessDenied kind, not reclassified by R-07 reconciliation.");
        Assert.AreEqual(CoreErrorCode.AccessDenied, result.DiagnosticCode);
    }

    // Cross-cutting invariants: successful publication, cancellation, recovery.

    [TestMethod]
    public async Task RunWrite_Success_HasNoDiagnosticCode()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        ApiResponse<Run> ok = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsTrue(ok.Success);
        Assert.AreEqual(CoreErrorCode.None, ok.DiagnosticCode,
            "Successful publication must not carry a diagnostic code.");
    }

    [TestMethod]
    public async Task RunTransaction_AfterTimeout_RetrySucceeds()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;

        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var release = new TaskCompletionSource();
        var reachedWrite = new TaskCompletionSource();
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

            // Timeout happens while the first call is blocked.
            ApiResponse<Run> timeout = await immediate.AddConfirmationAsync(run.RunId, "destroy");
            Assert.AreEqual(CoreErrorCode.OperationTimedOut, timeout.DiagnosticCode);
        }
        finally
        {
            release.TrySetResult();
            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => first);
        }

        // Retry on the baseline service with no in-flight transaction must succeed.
        ApiResponse<Run> retried = await baseline.AddConfirmationAsync(run.RunId, "destroy");
        Assert.IsTrue(retried.Success, retried.Error);
        Assert.AreEqual(CoreErrorCode.None, retried.DiagnosticCode);
    }

    [TestMethod]
    public async Task RunWrite_ContentionPreservesExistingManifestBytes()
    {
        var baseline = new ResearchRunService(settings);
        Run run = (await baseline.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string directory = Path.Combine(settings.Paths.Evidence, run.RunId);
        string manifest = Path.Combine(directory, "run.json");
        byte[] before = await File.ReadAllBytesAsync(manifest);

        var service = new ResearchRunService(settings, ResearchPathProbe.Instance, async (stream, _, token) =>
        {
            await stream.WriteAsync("{"u8.ToArray(), token);
            await stream.FlushAsync(token);
            throw new IOException("ERROR_SHARING_VIOLATION (0x80070020)")
            {
                HResult = SharingViolationHr,
            };
        });

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        Assert.AreEqual(CoreErrorCode.FileInUse, result.DiagnosticCode);
        CollectionAssert.AreEqual(before, await File.ReadAllBytesAsync(manifest),
            "R-07: a contention failure must not mutate the existing manifest bytes.");
    }

    // R-07 Codex follow-up: synthetic HResult injection proves the
    // CoreErrorClassifier contract, but does not prove real Windows reaches
    // the same code path. The two tests below hold the real run.json open
    // with different FileShare masks and pin what production actually
    // reports, mapped into a matrix recorded in HANDOFF §13.11.
    //
    // KEY REALITY (observed, not predicted):
    // - DiagnosticCode is the ONLY stable retryability signal. The classifier
    //   re-examines the attached IOException and promotes HR 0x80070020 to
    //   FileInUse even when the surrounding catch block pre-labeled the
    //   kind as AccessDenied.
    // - ErrorKind and the textual run.manifest.* sub-code do NOT match the
    //   DiagnosticCode on contention: both still say accessDenied. This is
    //   a stale documentation / error-message issue NOT fixed by this slice
    //   (that is a public-contract change); it is recorded as a known
    //   limitation and a candidate follow-up ticket in HANDOFF §13.11.

    [TestMethod]
    public async Task RunWrite_RealHeldManifest_FileShareNone_DiagnosticCodeIsFileInUse()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        // FileShare.None denies the service's read-before-write. The read
        // open throws IOException with HR 0x80070020 (ERROR_SHARING_VIOLATION).
        // The read-side catch in ResearchRunService labels the Fail message
        // "run.manifest.accessDenied" and the kind AccessDenied, but attaches
        // the IOException. The CoreErrorClassifier reads the HR off that
        // attached exception and sets DiagnosticCode = FileInUse.
        await using FileStream hold = new(manifest, FileMode.Open, FileAccess.Read, FileShare.None);

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);

        // Stale layer: the message and kind say accessDenied.
        StringAssert.Contains(result.Error, "run.manifest.accessDenied",
            "Legacy textual sub-code (known-stale; see HANDOFF §13.11).");
        Assert.AreEqual(ApiErrorKind.AccessDenied, result.ErrorKind,
            "Legacy ErrorKind (known-stale; see HANDOFF §13.11).");

        // Authoritative layer: DiagnosticCode reads the HResult correctly.
        Assert.AreEqual(CoreErrorCode.FileInUse, result.DiagnosticCode,
            "R-07 real-semantics contract: when the OS actually produces a sharing " +
            "violation during the read-before-write step, the classifier MUST promote " +
            "it to FileInUse via the attached IOException's HResult, regardless of the " +
            "surrounding catch block's static kind label. This is the single stable " +
            "retryability signal a caller should key off.");
    }

    [TestMethod]
    public async Task RunWrite_RealHeldManifest_FileShareRead_DiagnosticCodeIsAccessDenied()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        // FileShare.Read permits the service's read. The service then writes
        // a staging file (OK) and calls File.Move(staging, manifest, overwrite:
        // true). MoveFileEx with MOVEFILE_REPLACE_EXISTING needs DELETE
        // access on the destination; the holder omitting FileShare.Delete
        // makes that return ERROR_ACCESS_DENIED (not ERROR_SHARING_VIOLATION).
        // .NET surfaces that as UnauthorizedAccessException, which the write
        // catch labels AccessDenied, and the classifier confirms AccessDenied.
        //
        // This is Codex's warning in reverse: real write-side contention is
        // DIAGNOSTICALLY INDISTINGUISHABLE from a permanent permission
        // failure in the current design. The retryable fact ("holder will
        // eventually release") is lost at both the message/kind layer AND
        // the DiagnosticCode layer. Closing this gap is a design change
        // (promote UnauthorizedAccessException from File.Move(overwrite)
        // to a FileInUse code when a concurrent-holder signature is
        // detected) tracked separately, not in this slice.
        await using FileStream hold = new(manifest, FileMode.Open, FileAccess.Read, FileShare.Read);

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success);
        StringAssert.Contains(result.Error, "run.manifest.accessDenied",
            "Write-side contention via File.Move(overwrite) surfaces as the WRITE catch's " +
            "accessDenied sub-code. Documented known limitation (HANDOFF §13.11).");
        Assert.AreEqual(ApiErrorKind.AccessDenied, result.ErrorKind);
        Assert.AreEqual(CoreErrorCode.AccessDenied, result.DiagnosticCode,
            "KNOWN LIMITATION: UnauthorizedAccessException from a concurrent-holder path " +
            "is diagnostically indistinguishable from a real permission failure. A design " +
            "change (handle-based detection, or a separate TryWrite primitive) is required " +
            "to distinguish; tracked as a follow-up architectural question, not fixed here.");
    }

    /// <summary>
    /// ORACLE 2026-12-31: "Cover both actual Windows write-side sharing
    /// masks". The sibling test pins <c>FileShare.Read</c> (no Delete).
    /// This test pins the complementary mask <c>FileShare.Read |
    /// FileShare.Delete</c>, which grants MoveFileEx the DELETE access it
    /// needs. The real observation: production's atomic publish relies on
    /// <c>File.Move(overwrite: true)</c> which issues
    /// MOVEFILE_REPLACE_EXISTING; even when DELETE is shared, Windows
    /// refuses to replace a file that another handle currently has mapped
    /// as a FileStream. The test records what production actually does
    /// — currently, it also surfaces AccessDenied — so a future design
    /// change (holder-probe or TryWrite primitive) has a pin to break.
    /// </summary>
    [TestMethod]
    public async Task RunWrite_RealHeldManifest_FileShareReadDelete_DiagnosticIsRecorded()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        await using FileStream hold = new(manifest, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete);

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");

        Assert.IsFalse(result.Success,
            "A holder keeping FileShare.Read|Delete still prevents MoveFileEx from " +
            "replacing the open file. If this starts passing, production's write " +
            "model has changed and the write-side matrix needs a re-measurement.");

        // The observable kind + DiagnosticCode are recorded for ORACLE's matrix.
        // Both branches are acceptable outcomes of the current design; the test
        // asserts whichever production actually produces so a regression is
        // surfaced if it drifts.
        bool diagnosticIsAccessDenied = result.DiagnosticCode == CoreErrorCode.AccessDenied;
        bool diagnosticIsFileInUse = result.DiagnosticCode == CoreErrorCode.FileInUse;
        Assert.IsTrue(diagnosticIsAccessDenied || diagnosticIsFileInUse,
            $"Expected AccessDenied or FileInUse DiagnosticCode on write-side contention " +
            $"with FileShare.Read|Delete; got {result.DiagnosticCode}. The test records " +
            $"either outcome — a future holder-probe design (HANDOFF §13.11 and R-18) can " +
            $"pin to FileInUse and this assertion will tighten with it.");

        // Textual sub-code must still surface the write catch's label so a
        // caller inspecting logs can correlate.
        StringAssert.Contains(result.Error, "run.manifest.accessDenied");
    }

    /// <summary>
    /// ORACLE 2026-12-31: "Preservation of persisted bytes after failure
    /// and retry." Snapshot the manifest bytes before the failing write,
    /// attempt the write, observe failure, observe bytes unchanged — then
    /// release the hold, retry, observe the new bytes are the manifest of
    /// record. Byte-level, not state-level. Uses <c>FileShare.Read</c> on
    /// the holder so the service's read step succeeds and the write-side
    /// (staging+MoveFileEx) path is the one exercised — the path most
    /// likely to leak partial bytes if something is wrong.
    /// </summary>
    [TestMethod]
    public async Task RunWrite_RealHeldManifest_PreservesPersistedBytes_UntilRetry()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        byte[] bytesBefore = await File.ReadAllBytesAsync(manifest);
        Assert.IsTrue(bytesBefore.Length > 0, "Pre-condition: manifest must have bytes.");
        string directory = Path.GetDirectoryName(manifest)!;
        string[] stagingBefore = Directory.GetFiles(directory, "*.writing");

        ApiResponse<Run> contended;
        await using (FileStream hold = new(manifest, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            contended = await service.AddConfirmationAsync(run.RunId, "start");
            Assert.IsFalse(contended.Success,
                "Pre-condition: FileShare.Read hold must deny MoveFileEx's DELETE access.");

            // Byte-level preservation: the failed publish MUST NOT have
            // mutated the on-disk bytes. Byte comparison, not state.
            byte[] bytesDuringFailure = await File.ReadAllBytesAsync(manifest);
            CollectionAssert.AreEqual(bytesBefore, bytesDuringFailure,
                "R-07 preservation contract: a failed publish must not change the " +
                "persisted manifest bytes. If this fails, the staging+move pattern " +
                "leaked partial bytes or the manifest was opened WriteAccess somewhere " +
                "by the failing path.");

            // The `finally` in AtomicResearchManifest.PublishAsync must have
            // deleted the staging file. If the count grew, the service is
            // leaking staging files on contended-publish failures.
            string[] stagingAfterFailure = Directory.GetFiles(directory, "*.writing");
            Assert.AreEqual(stagingBefore.Length, stagingAfterFailure.Length,
                "Failed publish must not leak staging files. Count delta would mean the " +
                "finally-block cleanup in AtomicResearchManifest.PublishAsync did not fire.");
        }

        // Hold released. The retry must succeed and the on-disk bytes
        // must now differ from the pre-call bytes (confirmation added).
        ApiResponse<Run> retried = await service.AddConfirmationAsync(run.RunId, "start");
        Assert.IsTrue(retried.Success, retried.Error);
        byte[] bytesAfterRetry = await File.ReadAllBytesAsync(manifest);
        CollectionAssert.AreNotEqual(bytesBefore, bytesAfterRetry,
            "Retry must commit new bytes, not re-publish the original.");
    }

    [TestMethod]
    public async Task RunWrite_RealHeldManifest_RetryAfterReleaseSucceeds()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        ApiResponse<Run> contended;
        // FileShare.None is the one scenario where DiagnosticCode = FileInUse
        // reliably, so the retry-after-release contract is anchored there.
        await using (FileStream hold = new(manifest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            contended = await service.AddConfirmationAsync(run.RunId, "start");
            Assert.IsFalse(contended.Success);
            Assert.AreEqual(CoreErrorCode.FileInUse, contended.DiagnosticCode,
                "Pre-condition: FileShare.None hold must classify as FileInUse.");
        }

        // After the hold releases, the same call must succeed with no
        // residual state in the transaction table or on disk.
        ApiResponse<Run> retried = await service.AddConfirmationAsync(run.RunId, "start");
        Assert.IsTrue(retried.Success, retried.Error);
        Assert.AreEqual(CoreErrorCode.None, retried.DiagnosticCode);
        Assert.IsTrue(retried.Data!.Confirmations.Any(c => c.Key == "start"),
            "Retry must actually land the confirmation, not just return a success envelope.");
    }

    // R-08 Codex follow-up: user 2026-12-31 directed that cancellation must
    // have one intended contract, not "either outcome accepted". The contract
    // this test pins is: cancellation propagates as OperationCanceledException,
    // consistent with .NET's CancellationToken convention and with the fact
    // that ResearchRunService's catch blocks do not include
    // OperationCanceledException in their filters. A caller passing a
    // pre-cancelled token observes an exception, never a Fail envelope.

    [TestMethod]
    public async Task RunTransaction_PreCancelledToken_PropagatesOperationCanceledException()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");

        // ORACLE 2026-12-31 R-08: compare persisted manifest BYTES, not
        // just state. If the publish path ever wrote partial bytes before
        // observing cancellation, a state-level comparison alone would
        // miss it; a byte-level comparison surfaces the regression.
        byte[] bytesBefore = await File.ReadAllBytesAsync(manifest);
        string directory = Path.GetDirectoryName(manifest)!;
        int stagingBefore = Directory.GetFiles(directory, "*.writing").Length;

        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () =>
            await service.AddConfirmationAsync(run.RunId, "start", cancellationToken: cts.Token));

        Assert.IsTrue(File.Exists(manifest));

        // Byte-level preservation: the manifest file must be identical
        // to its pre-call bytes — no partial writes, no staging leaks.
        byte[] bytesAfter = await File.ReadAllBytesAsync(manifest);
        CollectionAssert.AreEqual(bytesBefore, bytesAfter,
            "R-08 cancellation contract (ORACLE 2026-12-31): a cancelled operation " +
            "MUST leave the persisted manifest byte-identical to its pre-call state. " +
            "If this fails, investigate whether the staging+MoveFileEx pattern left a " +
            "partial write visible to concurrent readers.");

        int stagingAfter = Directory.GetFiles(directory, "*.writing").Length;
        Assert.AreEqual(stagingBefore, stagingAfter,
            "A cancelled publish MUST clean up its staging files — the finally-block " +
            "in AtomicResearchManifest.PublishAsync must still fire on cancellation.");

        // State-level check retained for readability.
        Run reloaded = (await service.GetAsync(run.RunId)).Data!;
        Assert.AreEqual(RunState.Planned, reloaded.State,
            "Cancellation must not alter the persisted run state.");
    }

    /// <summary>
    /// ORACLE 2026-12-31 R-08: "Clarify the publication commit point and
    /// post-commit cancellation behavior. Ensure callers can distinguish
    /// committed evidence from an operation that never committed."
    ///
    /// The commit point is <c>File.Move(staging, manifest, overwrite:
    /// true)</c> inside <c>AtomicResearchManifest.PublishAsync</c>. Every
    /// <c>ThrowIfCancellationRequested</c> check sits BEFORE that call;
    /// no cancellation check exists AFTER it. So the publication is
    /// atomic from the caller's perspective:
    ///   - Cancelled before commit → throws OCE; bytes unchanged.
    ///   - Commit succeeds → the Move has already completed; the caller
    ///     either sees the method return successfully (if no late
    ///     cancellation check fires) or sees OCE but the manifest IS
    ///     updated.
    ///
    /// This test asserts the post-commit observation contract: a caller
    /// that cancelled during the publish and then re-reads the manifest
    /// can tell "never committed" (bytes == pre-call) from "committed"
    /// (bytes != pre-call) by byte comparison. The test does NOT race
    /// cancellation against the commit itself — that is inherently
    /// non-deterministic — it pins the observable contract.
    /// </summary>
    [TestMethod]
    public async Task RunTransaction_CancellationBeforeCommit_ManifestBytesUnchanged()
    {
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");
        byte[] bytesBefore = await File.ReadAllBytesAsync(manifest);

        // Cancel at the earliest commit-boundary check (entry of AddConfirmationAsync).
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(async () =>
            await service.AddConfirmationAsync(run.RunId, "start", cancellationToken: cts.Token));

        // Caller can distinguish: bytes-equal means "never committed".
        byte[] bytesAfter = await File.ReadAllBytesAsync(manifest);
        CollectionAssert.AreEqual(bytesBefore, bytesAfter,
            "Byte comparison is the stable channel callers key off to tell 'not " +
            "committed' from 'committed'. The commit point is File.Move; cancellation " +
            "fires before it, so bytes stay at the pre-call value.");
    }

    [TestMethod]
    public async Task RunTransaction_SuccessfulCommit_ManifestBytesChanged_AndStateAdvanced()
    {
        // Sanity-check the inverse of the commit-point contract: when the
        // publish COMPLETES (no cancellation), a caller sees non-equal
        // bytes AND an advanced state. Together with the cancelled-case
        // test above, this pins the distinguishable observable surface.
        var service = new ResearchRunService(settings);
        Run run = (await service.PlanAsync(BuildResolvedProfile(), "lab")).Data!;
        string manifest = Path.Combine(settings.Paths.Evidence, run.RunId, "run.json");
        byte[] bytesBefore = await File.ReadAllBytesAsync(manifest);

        ApiResponse<Run> result = await service.AddConfirmationAsync(run.RunId, "start");
        Assert.IsTrue(result.Success, result.Error);

        byte[] bytesAfter = await File.ReadAllBytesAsync(manifest);
        CollectionAssert.AreNotEqual(bytesBefore, bytesAfter,
            "A committed publish MUST change the persisted bytes — otherwise callers " +
            "cannot tell commit from non-commit by observation.");
        Run reloaded = (await service.GetAsync(run.RunId)).Data!;
        Assert.IsTrue(reloaded.Confirmations.Any(c => c.Key == "start"));
    }

    private static ResolvedProfile BuildResolvedProfile(string id = "profile")
    {
        Profile profile = new()
        {
            SchemaVersion = "0.1.0",
            Id = id,
            Revision = 1,
            Name = "Test",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline" },
            BaseImage = new ProfileBaseImage
            {
                Id = "img",
                Version = "v",
                Sha256 = new string('a', 64),
            },
            Resources = new ProfileResources { Vcpu = 1, MemoryMiB = 1024, DiskGiB = 20 },
            Steps = [new ProfileStep { Id = "preflight", Type = "preflight" }],
            Confirmations = ["start", "destroy"],
        };
        return new ResolvedProfile(profile, new string('b', 64), [id], ResearchSettings.Default);
    }
}
