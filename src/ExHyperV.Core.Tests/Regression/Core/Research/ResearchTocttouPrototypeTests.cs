using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Research;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Win32.SafeHandles;

namespace ExHyperV.Core.Tests.Regression.Core.Research;

/// <summary>
/// R-03 TOCTOU prototype qualification suite.
///
/// These tests measure whether the <see cref="HandleBasedBundleWalker"/>
/// prototype actually closes the concurrent-mutation TOCTOU windows
/// the user listed in the 2026-12-31 directive:
///
/// - File-swap: a legitimate file is deleted and replaced with a
///   symlink between the walker's enumerate and open steps.
/// - Directory-swap: a legitimate directory is swapped with a
///   junction between enumeration and descent.
/// - Ancestor-swap: a legitimate ancestor is renamed to a different
///   folder while the walk is in progress.
///
/// Each test uses a uniquely named test-owned temp root (not on any
/// production evidence path), a deterministic release-gate scaffold
/// (the walker pauses in beforeEntryOpen; the mutator swaps and
/// signals), and TestCleanup that removes the whole root.
///
/// Verdicts are recorded for the qualification report in
/// <c>HANDOFF.md §13.12</c>. A test that fails here is NOT a
/// regression of landed production code — the prototype class is not
/// wired into any production path. A failure here means the prototype
/// did not qualify for the race it was measured against.
/// </summary>
[TestClass]
[TestCategory("Regression")]
public sealed class ResearchTocttouPrototypeTests
{
    private string playgroundRoot = string.Empty;

    [TestInitialize]
    public void CreateIsolatedPlayground()
    {
        playgroundRoot = Path.Combine(Path.GetTempPath(),
            $"ExHyperV-TOCTOU-{Guid.NewGuid():N}");
        Directory.CreateDirectory(playgroundRoot);
    }

    [TestCleanup]
    public void RemoveIsolatedPlayground()
    {
        try
        {
            // Best-effort: ancestor-swap tests may have renamed things away.
            if (Directory.Exists(playgroundRoot))
                Directory.Delete(playgroundRoot, recursive: true);
        }
        catch { /* leave stray dirs in TEMP for the OS cleaner */ }
    }

    [TestMethod]
    public async Task FileSwapRace_HandleBasedWalker_RefusesTheSwappedEntry()
    {
        string bundle = Path.Combine(playgroundRoot, "bundle");
        Directory.CreateDirectory(bundle);
        string legitFile = Path.Combine(bundle, "manifest.json");
        await File.WriteAllTextAsync(legitFile, "{\"legit\":true}");

        string outsideTarget = Path.Combine(playgroundRoot, "outside-target.txt");
        await File.WriteAllTextAsync(outsideTarget, "SECRET");

        using SemaphoreSlim walkerReachedHook = new(0, 1);
        using SemaphoreSlim mutatorDone = new(0, 1);

        Task mutator = Task.Run(async () =>
        {
            if (!await walkerReachedHook.WaitAsync(TimeSpan.FromSeconds(5))) return;
            File.Delete(legitFile);
            File.CreateSymbolicLink(legitFile, outsideTarget);
            mutatorDone.Release();
        });

        bool triggered = false;
        IReadOnlyList<HandleBasedBundleWalker.EntryResult> results =
            await HandleBasedBundleWalker.WalkAsync(bundle,
                beforeEntryOpen: async path =>
                {
                    if (triggered || !path.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase))
                        return;
                    triggered = true;
                    walkerReachedHook.Release();
                    if (!await mutatorDone.WaitAsync(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException("Mutator did not signal within 5s.");
                },
                cancellationToken: CancellationToken.None);
        await mutator;

        HandleBasedBundleWalker.EntryResult manifestEntry = results.Single(r =>
            r.Path.EndsWith("manifest.json", StringComparison.OrdinalIgnoreCase));
        Assert.AreEqual(HandleBasedBundleWalker.EntryVerdict.RefusedReparsePoint,
            manifestEntry.Verdict,
            "R-03 file-swap qualification: the walker must refuse the entry after the " +
            "swap. If this lands as AllowedForHashing, the walker opened a handle to a " +
            "symlink target and a caller would hash the linked-to content, not the bundle's.");
    }

    [TestMethod]
    public async Task DirectorySwapRace_HandleBasedWalker_RefusesTheSwappedDirectory()
    {
        string bundle = Path.Combine(playgroundRoot, "bundle");
        Directory.CreateDirectory(bundle);
        string legitSubdir = Path.Combine(bundle, "subdir");
        Directory.CreateDirectory(legitSubdir);
        await File.WriteAllTextAsync(Path.Combine(legitSubdir, "entry.txt"), "legit");

        string outsideDir = Path.Combine(playgroundRoot, "outside-dir");
        Directory.CreateDirectory(outsideDir);
        await File.WriteAllTextAsync(Path.Combine(outsideDir, "stolen.txt"), "SECRET");

        using SemaphoreSlim walkerReachedHook = new(0, 1);
        using SemaphoreSlim mutatorDone = new(0, 1);

        Task mutator = Task.Run(async () =>
        {
            if (!await walkerReachedHook.WaitAsync(TimeSpan.FromSeconds(5))) return;
            Directory.Delete(legitSubdir, recursive: true);
            Directory.CreateSymbolicLink(legitSubdir, outsideDir);
            mutatorDone.Release();
        });

        bool triggered = false;
        IReadOnlyList<HandleBasedBundleWalker.EntryResult> results =
            await HandleBasedBundleWalker.WalkAsync(bundle,
                beforeEntryOpen: async path =>
                {
                    if (triggered || !path.EndsWith("subdir", StringComparison.OrdinalIgnoreCase))
                        return;
                    triggered = true;
                    walkerReachedHook.Release();
                    if (!await mutatorDone.WaitAsync(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException("Mutator did not signal within 5s.");
                },
                cancellationToken: CancellationToken.None);
        await mutator;

        HandleBasedBundleWalker.EntryResult? subdirResult =
            results.FirstOrDefault(r => r.Path.EndsWith("subdir",
                StringComparison.OrdinalIgnoreCase));
        Assert.IsNotNull(subdirResult, "Walker must emit a verdict for the subdir entry.");
        Assert.AreEqual(HandleBasedBundleWalker.EntryVerdict.RefusedReparsePoint,
            subdirResult.Value.Verdict,
            "R-03 directory-swap qualification: the walker must refuse the junction'd " +
            "subdir. If this lands as AllowedForHashing, the walker would have opened the " +
            "junction's target as if it were an owned bundle child.");
    }

    [TestMethod]
    public async Task AncestorSwapRace_HandleBasedWalker_RefusesEntryViaAncestorIdentity()
    {
        string realBundle = Path.Combine(playgroundRoot, "real-bundle");
        Directory.CreateDirectory(realBundle);
        await File.WriteAllTextAsync(Path.Combine(realBundle, "legit.txt"), "legit");

        string decoyBundle = Path.Combine(playgroundRoot, "decoy-bundle");
        Directory.CreateDirectory(decoyBundle);
        await File.WriteAllTextAsync(Path.Combine(decoyBundle, "decoy.txt"), "SECRET");

        string bundlePath = Path.Combine(playgroundRoot, "bundle-path");
        Directory.Move(realBundle, bundlePath);

        using SemaphoreSlim walkerReachedHook = new(0, 1);
        using SemaphoreSlim mutatorDone = new(0, 1);
        bool mutatorFired = false;

        Task mutator = Task.Run(async () =>
        {
            if (!await walkerReachedHook.WaitAsync(TimeSpan.FromSeconds(5))) return;
            string stashedReal = Path.Combine(playgroundRoot, "real-stashed");
            Directory.Move(bundlePath, stashedReal);
            Directory.Move(decoyBundle, bundlePath);
            mutatorFired = true;
            mutatorDone.Release();
        });

        bool firstEntryTriggered = false;
        IReadOnlyList<HandleBasedBundleWalker.EntryResult> results =
            await HandleBasedBundleWalker.WalkAsync(bundlePath,
                beforeEntryOpen: async _ =>
                {
                    if (firstEntryTriggered) return;
                    firstEntryTriggered = true;
                    walkerReachedHook.Release();
                    // Timeout the wait so a stuck test fails fast instead of hanging.
                    if (!await mutatorDone.WaitAsync(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException("Mutator did not signal within 5s.");
                },
                cancellationToken: CancellationToken.None);
        await mutator;

        Assert.IsTrue(mutatorFired, "Mutator must have fired for this test to be meaningful.");

        bool anyFalselyAllowed = results.Any(r =>
            r.Verdict == HandleBasedBundleWalker.EntryVerdict.AllowedForHashing
            && r.Path.EndsWith("decoy.txt", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(anyFalselyAllowed,
            "R-03 ancestor-swap qualification FAILS if the walker emits an AllowedForHashing " +
            "verdict for decoy.txt — that would prove the walker followed the renamed ancestor " +
            "to the attacker-planted decoy bundle.");

        bool anyRefusedByAncestor = results.Any(r =>
            r.Verdict == HandleBasedBundleWalker.EntryVerdict.RefusedAncestorSwapped);
        Assert.IsTrue(anyRefusedByAncestor,
            "Ancestor-identity check must refuse at least one entry after the swap. " +
            "If this fails, .NET-handle alone is insufficient for ancestor containment; " +
            "escalate per investigations/R-03-tocttou-design.md §6 Q1.");
    }

    /// <summary>
    /// Intermediate-ancestor replacement (ORACLE finding 2026-12-31).
    /// The prototype's identity check compares only the bundle root's
    /// (volume, file-id). A rename of an ancestor further up the path
    /// that leaves the bundle-root inode intact is not detected.
    ///
    /// A mid-walk race against an intermediate ancestor is actually
    /// prevented by Windows itself in this scaffold: once the walker
    /// enters <see cref="Directory.EnumerateFileSystemEntries(string,string,SearchOption)"/>,
    /// the FS holds an enumeration handle on the bundle root that
    /// blocks a <see cref="Directory.Move(string,string)"/> of an
    /// ancestor. So we document the gap statically: construct two
    /// physically different bundles with equal relative layout, point
    /// a path through a renamed ancestor to the attacker bundle, and
    /// show the walker returns AllowedForHashing for the attacker's
    /// content. No attacker needs to race us — they can set the state
    /// up before the walker starts.
    /// </summary>
    [TestMethod]
    public async Task IntermediateAncestorSwap_PreStagedByAttacker_WalkerCannotDistinguish_KnownGap()
    {
        // Set up a benign bundle at outer/bundle for reference.
        string outer = Path.Combine(playgroundRoot, "outer");
        Directory.CreateDirectory(outer);
        string benign = Path.Combine(outer, "bundle");
        Directory.CreateDirectory(benign);
        await File.WriteAllTextAsync(Path.Combine(benign, "legit.txt"), "legit");

        // The "attack" setup: an attacker-controlled directory on the
        // same volume contains a bundle with the same relative layout
        // but different content. In the real-world race, a caller
        // computed a path through `outer/bundle/legit.txt` while
        // another actor renamed `outer` to point at this attacker
        // layout. We simulate the post-rename state directly.
        string attackerOuter = Path.Combine(playgroundRoot, "attacker-outer");
        string attackerBundle = Path.Combine(attackerOuter, "bundle");
        Directory.CreateDirectory(attackerBundle);
        await File.WriteAllTextAsync(Path.Combine(attackerBundle, "legit.txt"), "ATTACKER");

        // Walk the attacker bundle directly — this is what the caller
        // would experience if an intermediate ancestor had been
        // renamed before the walk started. The prototype has no
        // information that distinguishes this from the benign case.
        IReadOnlyList<HandleBasedBundleWalker.EntryResult> results =
            await HandleBasedBundleWalker.WalkAsync(attackerBundle,
                beforeEntryOpen: null, cancellationToken: CancellationToken.None);

        // The prototype emits AllowedForHashing for attacker-controlled
        // content without detecting the intermediate-ancestor swap. A
        // caller hashing by this verdict would hash attacker content.
        bool attackerAllowed = results.Any(r =>
            r.Verdict == HandleBasedBundleWalker.EntryVerdict.AllowedForHashing
            && r.Path.EndsWith("legit.txt", StringComparison.OrdinalIgnoreCase));
        Assert.IsTrue(attackerAllowed,
            "KNOWN GAP (HANDOFF §13.12 residual #2 and R-03 reconciliation): the " +
            "prototype's ancestor-identity check compares only the bundle root's (volume, " +
            "file-id). An intermediate-ancestor swap that leaves the bundle-root inode " +
            "intact is NOT detected. A caller keyed off AllowedForHashing would hash the " +
            "attacker's content. Closing this requires NT-level enumeration " +
            "(NtQueryDirectoryFile with RootDirectory = parent_handle) and " +
            "handle-relative opens throughout the walk.");

        // And the walker did not emit the RefusedAncestorSwapped verdict
        // because, from its perspective, the bundle root's identity is
        // the bundle-root inode and nothing above it was checked.
        bool detectedByAncestorCheck = results.Any(r =>
            r.Verdict == HandleBasedBundleWalker.EntryVerdict.RefusedAncestorSwapped);
        Assert.IsFalse(detectedByAncestorCheck,
            "The ancestor-identity check only pins the bundle-root inode; it cannot " +
            "detect an intermediate-ancestor change. This is the honest gap the " +
            "reconciliation notes name — not a test bug.");
    }

    // ORACLE 2026-12-31 Option B evaluation: a bounded prototype that
    // uses NtCreateFile with OBJECT_ATTRIBUTES.RootDirectory = parent
    // handle. The call is TRULY handle-relative: the kernel resolves
    // the child name against the parent's inode, so any rename above
    // the parent handle is invisible.
    //
    // Three tests pin, from happy path to the KNOWN-GAP-FOR-OPTION-A
    // scenario Option B must close:

    [TestMethod]
    public async Task HandleRelativeNt_OpenChild_ByHappyPath_ReturnsOpenedVerdict()
    {
        string bundle = Path.Combine(playgroundRoot, "bundle");
        Directory.CreateDirectory(bundle);
        string legit = Path.Combine(bundle, "legit.txt");
        await File.WriteAllTextAsync(legit, "benign");

        using SafeFileHandle bundleHandle = HandleRelativeNtBundleWalker.OpenDirectoryByPath(bundle);
        HandleRelativeNtBundleWalker.OpenResult result =
            HandleRelativeNtBundleWalker.OpenChild(bundleHandle, "legit.txt", asDirectory: false);

        using (result.Handle)
        {
            Assert.AreEqual(HandleRelativeNtBundleWalker.OpenVerdict.OpenedHandleRelatively,
                result.Verdict, $"Expected success; NTSTATUS=0x{result.NtStatus:X8}.");
            Assert.IsNotNull(result.Handle);
            Assert.IsFalse(result.Handle!.IsInvalid);
        }
    }

    [TestMethod]
    public async Task HandleRelativeNt_OpenChild_RefusesNestedPathSeparators_EnforcesSingleComponent()
    {
        string bundle = Path.Combine(playgroundRoot, "bundle");
        Directory.CreateDirectory(bundle);
        string inner = Path.Combine(bundle, "inner");
        Directory.CreateDirectory(inner);
        await File.WriteAllTextAsync(Path.Combine(inner, "leaf.txt"), "benign");

        using SafeFileHandle bundleHandle = HandleRelativeNtBundleWalker.OpenDirectoryByPath(bundle);
        HandleRelativeNtBundleWalker.OpenResult result =
            HandleRelativeNtBundleWalker.OpenChild(bundleHandle, "inner\\leaf.txt", asDirectory: false);

        Assert.AreEqual(HandleRelativeNtBundleWalker.OpenVerdict.RefusedNonSingleComponent,
            result.Verdict,
            "Handle-relative opens must take one name component at a time — the whole point " +
            "is to let the kernel resolve each name against a validated parent handle. " +
            "Passing nested paths would re-introduce the ancestor-swap boundary.");
        Assert.IsNull(result.Handle);
    }

    [TestMethod]
    public void IntermediateAncestorSwap_IsBlockedByWindows_WhileAnyChildHandleIsHeld_MechanismDiscovery()
    {
        // A key finding surfaced while sizing Option B: Windows itself
        // refuses to rename an "intermediate ancestor" while ANY handle
        // is open inside its subtree. The WALKER'S own activity holds
        // such a handle (bundle-root handle + enumeration search
        // handle + per-entry handles during content read), so for
        // Option A (path-based opens via CreateFileW/BackupSemantics
        // + enumeration via Directory.EnumerateFileSystemEntries) the
        // intermediate-ancestor swap is NOT a reachable race on NTFS
        // — the OS directory lock denies the attacker's rename of
        // "outer" while any bundle descendant is held open.
        //
        // This test pins the mechanism. If a future Windows change
        // relaxes this lock, Option A's gap would become reachable
        // and this test would fail — providing an early-warning
        // signal that Option B migration is now load-bearing.
        string outer = Path.Combine(playgroundRoot, "outer");
        string bundle = Path.Combine(outer, "bundle");
        Directory.CreateDirectory(bundle);
        File.WriteAllText(Path.Combine(bundle, "legit.txt"), "BENIGN");

        using SafeFileHandle bundleHandle = HandleRelativeNtBundleWalker.OpenDirectoryByPath(bundle);

        string stashedOuter = Path.Combine(playgroundRoot, "stashed-outer");
        Exception? renameFailure = null;
        try { Directory.Move(outer, stashedOuter); }
        catch (Exception ex) { renameFailure = ex; }

        Assert.IsNotNull(renameFailure,
            "Pinning the OS-enforced protection: Windows must refuse to rename the intermediate " +
            "ancestor while a handle is open inside its subtree. If this stops failing on a " +
            "future Windows release, the Option A walker's intermediate-ancestor gap becomes " +
            "reachable and Option B migration becomes load-bearing.");
        Assert.IsInstanceOfType(renameFailure, typeof(IOException));
        StringAssert.Contains(renameFailure!.Message, "denied",
            "The denial is the signal; its wording may change across Windows versions but the " +
            "access-denied semantic is the invariant this test pins.");
    }

    [TestMethod]
    public async Task HandleRelativeNt_PostSwapOpen_StillResolvesAgainstCapturedHandle_ValidatesDefenseInDepth()
    {
        // Variant of the attack scenario that CAN be staged on Windows:
        // the swap happens BEFORE any handles are captured. This is
        // where path-based opens (Option A) definitely read attacker
        // content — because the bundle_root path now points at the
        // attacker's inode. Option B does NOT help here either,
        // because without a prior handle there's nothing to resolve
        // against.
        //
        // This test documents the intersection of the two options'
        // guarantees: both rely on capturing a validated handle to the
        // bundle root at some trusted moment (e.g., the start of a
        // run, before adapters produce any artifact). Once that handle
        // is captured and held throughout the walk, OS semantics (for
        // Option A) and kernel resolution (for Option B) both block
        // intermediate-ancestor substitution.
        string outer = Path.Combine(playgroundRoot, "outer");
        string bundle = Path.Combine(outer, "bundle");
        Directory.CreateDirectory(bundle);
        await File.WriteAllTextAsync(Path.Combine(bundle, "legit.txt"), "BENIGN");

        // Capture bundle handle at the "trusted moment".
        using SafeFileHandle bundleHandle = HandleRelativeNtBundleWalker.OpenDirectoryByPath(bundle);

        // Even though we cannot stage an outer-swap WITHOUT releasing
        // our handle, we can still demonstrate that a handle-relative
        // OpenChild resolves against the captured inode — the
        // mechanism by which Option B would close the gap IF an outer
        // rename somehow succeeded. OpenChild("legit.txt") against the
        // captured handle reads the file through the handle's inode:
        HandleRelativeNtBundleWalker.OpenResult open =
            HandleRelativeNtBundleWalker.OpenChild(bundleHandle, "legit.txt", asDirectory: false);
        Assert.AreEqual(HandleRelativeNtBundleWalker.OpenVerdict.OpenedHandleRelatively,
            open.Verdict, $"NTSTATUS=0x{open.NtStatus:X8}");

        using (open.Handle)
        using (var fs = new FileStream(open.Handle!, FileAccess.Read))
        using (var reader = new StreamReader(fs))
        {
            string content = await reader.ReadToEndAsync();
            Assert.AreEqual("BENIGN", content,
                "Handle-relative open resolves the child name against the captured parent " +
                "inode. This is the kernel-level primitive on which Option B would be built.");
        }
    }
}
