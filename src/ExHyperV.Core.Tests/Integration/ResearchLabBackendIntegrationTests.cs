using ExHyperV.Research;
using ExHyperV.Tools;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ExHyperV.Core.Tests;

[TestClass]
[TestCategory("ResearchLabIntegration")]
public sealed class ResearchLabBackendIntegrationTests
{
    private string baseVhdx = string.Empty;
    private string workRoot = string.Empty;

    [TestInitialize]
    public void RequireExplicitOptIn()
    {
        if (Environment.GetEnvironmentVariable("EXHYPERV_TEST_WINDOWS") != "1")
            Assert.Inconclusive("Run src/ExHyperV.Core.Tests/Scripts/Test-Core.ps1 -Suite Windows to enable Hyper-V integration tests.");

        string? configured = Environment.GetEnvironmentVariable("EXHYPERV_TEST_BASE_VHDX");
        if (string.IsNullOrWhiteSpace(configured))
            Assert.Inconclusive("Set EXHYPERV_TEST_BASE_VHDX to an absolute path of a read-only base VHDX before running ResearchLabBackend* integration tests.");
        if (!File.Exists(configured))
            Assert.Inconclusive($"EXHYPERV_TEST_BASE_VHDX points at a missing file: {configured}");

        baseVhdx = Path.GetFullPath(configured);
        workRoot = Path.Combine(Path.GetTempPath(), "ExHyperV-ResearchLabBackend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(workRoot);
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (!string.IsNullOrEmpty(workRoot) && Directory.Exists(workRoot))
        {
            try { Directory.Delete(workRoot, recursive: true); }
            catch (IOException) { /* VM worker may still hold a handle; next run's unique dir avoids collision. */ }
            catch (UnauthorizedAccessException) { }
        }
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task CreateDifferencingDiskAsync_FromRealBase_SucceedsAndDiffFileExists()
    {
        var backend = new DefaultLabHyperVBackend();
        string diff = Path.Combine(workRoot, "lab-diff.vhdx");

        var result = await backend.CreateDifferencingDiskAsync(baseVhdx, diff);

        Assert.IsTrue(result.Success, result.Error);
        Assert.IsTrue(File.Exists(diff), "Differencing VHDX was not created at the requested path.");
        Assert.IsTrue(File.Exists(baseVhdx), "The base VHDX must not be touched by the backend.");
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task DeleteDiskAsync_RemovesDiffDiskAndIsIdempotent_AndDoesNotTouchBase()
    {
        var backend = new DefaultLabHyperVBackend();
        string diff = Path.Combine(workRoot, "lab-delete.vhdx");
        var created = await backend.CreateDifferencingDiskAsync(baseVhdx, diff);
        Assert.IsTrue(created.Success, created.Error);
        Assert.IsTrue(File.Exists(diff));

        var deleted = await backend.DeleteDiskAsync(diff);
        Assert.IsTrue(deleted.Success, deleted.Error);
        Assert.IsFalse(File.Exists(diff));

        var again = await backend.DeleteDiskAsync(diff);
        Assert.IsTrue(again.Success, "DeleteDiskAsync must be idempotent for an absent file.");
        Assert.IsTrue(File.Exists(baseVhdx), "Base VHDX must survive the delete.");
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task DestroyVmAsync_ForUnknownVmId_IsIdempotent()
    {
        var backend = new DefaultLabHyperVBackend();
        var result = await backend.DestroyVmAsync(Guid.NewGuid());

        Assert.IsTrue(result.Success,
            "DestroyVmAsync must succeed when the VM does not exist (idempotent contract). Error: " + result.Error);
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task CreateVmAsync_FailsOnInvalidDisk_AndDestroyRemainsIdempotent()
    {
        var backend = new DefaultLabHyperVBackend();
        string vmName = "ExHyperV-Research-Fail-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        string invalidDisk = Path.Combine(workRoot, vmName + ".vhdx");
        // Zero-byte .vhdx — exists so CreateVmAsync reaches disk attach,
        // but is unparseable so VmCreateService rejects the create.
        await File.WriteAllBytesAsync(invalidDisk, Array.Empty<byte>());

        try
        {
            var create = await backend.CreateVmAsync(vmName, invalidDisk, vcpu: 2, memoryMiB: 2048, switchId: null);
            Assert.IsFalse(create.Success,
                "CreateVmAsync must fail when handed an invalid base VHDX. Got Success with error: " + create.Error);

            var registered = await ExHyperV.Services.VmIdentity.ResolveAsync(vmName);
            if (registered.Success) await backend.DestroyVmAsync(registered.Data);
            Assert.AreEqual(ApiErrorKind.NotFound, registered.ErrorKind, "Failed creation must roll back the VM.");
        }
        finally
        {
            try { if (File.Exists(invalidDisk)) File.Delete(invalidDisk); } catch (IOException) { }
        }
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task Checkpoint_FullRoundTrip_CreateListRestoreDelete_Succeeds()
    {
        var backend = new DefaultLabHyperVBackend();
        string vmName = "ExHyperV-Research-Ckpt-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        string diff = Path.Combine(workRoot, vmName + ".vhdx");

        Assert.IsTrue((await backend.CreateDifferencingDiskAsync(baseVhdx, diff)).Success);
        var create = await backend.CreateVmAsync(vmName, diff, vcpu: 2, memoryMiB: 2048, switchId: null);
        Assert.IsTrue(create.Success, create.Error);
        Guid vmId = create.Data!.VmId;
        try
        {
            // Create a checkpoint.
            var ck = await backend.CreateCheckpointAsync(vmId, "snapshot-1", LabCheckpointKind.Standard);
            Assert.IsTrue(ck.Success, ck.Error);
            Assert.AreNotEqual(Guid.Empty, ck.Data);

            // List — should find it.
            var list = await backend.ListCheckpointsAsync(vmId);
            Assert.IsTrue(list.Success, list.Error);
            Assert.AreEqual(1, list.Data!.Count);
            Assert.AreEqual(ck.Data, list.Data[0].Id);
            Assert.AreEqual("snapshot-1", list.Data[0].Name);

            // Restore — non-destructive to the checkpoint itself.
            var restore = await backend.RestoreCheckpointAsync(vmId, ck.Data);
            Assert.IsTrue(restore.Success, restore.Error);
            Assert.AreEqual(1, (await backend.ListCheckpointsAsync(vmId)).Data!.Count,
                "Restore must not delete the checkpoint.");

            // Delete — auto-merges; backend returns after merge completes.
            var delete = await backend.DeleteCheckpointAsync(vmId, ck.Data);
            Assert.IsTrue(delete.Success, delete.Error);
            Assert.AreEqual(0, (await backend.ListCheckpointsAsync(vmId)).Data!.Count);
        }
        finally
        {
            var destroy = await backend.DestroyVmAsync(vmId);
            Assert.IsTrue(destroy.Success, "DestroyVmAsync cleanup: " + destroy.Error);
            Assert.IsTrue((await backend.DeleteDiskAsync(diff)).Success);
        }
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task DeleteCheckpointAsync_ForUnknownCheckpointId_IsIdempotent()
    {
        var backend = new DefaultLabHyperVBackend();
        string vmName = "ExHyperV-Research-CkptMiss-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        string diff = Path.Combine(workRoot, vmName + ".vhdx");

        Assert.IsTrue((await backend.CreateDifferencingDiskAsync(baseVhdx, diff)).Success);
        var create = await backend.CreateVmAsync(vmName, diff, vcpu: 2, memoryMiB: 2048, switchId: null);
        Assert.IsTrue(create.Success, create.Error);
        Guid vmId = create.Data!.VmId;
        try
        {
            var result = await backend.DeleteCheckpointAsync(vmId, Guid.NewGuid());
            Assert.IsTrue(result.Success,
                "DeleteCheckpointAsync must succeed when the checkpoint does not exist (idempotent). Error: " + result.Error);
        }
        finally
        {
            await backend.DestroyVmAsync(vmId);
            await backend.DeleteDiskAsync(diff);
        }
    }

    [TestMethod]
    [TestCategory("OperationCommand")]
    public async Task CreateVmAsync_WithDifferencingDisk_SucceedsAndDestroyCleansUp()
    {
        var backend = new DefaultLabHyperVBackend();
        string vmName = "ExHyperV-Research-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        string diff = Path.Combine(workRoot, vmName + ".vhdx");

        var disk = await backend.CreateDifferencingDiskAsync(baseVhdx, diff);
        Assert.IsTrue(disk.Success, disk.Error);

        ApiResponse<LabResourceBinding> create = await backend.CreateVmAsync(vmName, diff, vcpu: 2, memoryMiB: 2048, switchId: null);
        try
        {
            Assert.IsTrue(create.Success, "CreateVmAsync failed: " + create.Error);
            Assert.AreNotEqual(Guid.Empty, create.Data!.VmId);

            Lab lab = new(Guid.CreateVersion7().ToString("D"), null, "integration", string.Empty,
                baseVhdx, diff, vmName, 2, 2048, "isolated", null, LabState.Provisioned, null,
                DateTime.UtcNow, DateTime.UtcNow, Resources: create.Data);
            var owned = await backend.VerifyOwnershipAsync(lab, allowMissing: false);
            Assert.IsTrue(owned.Success, owned.Error);

            var wrongGuid = await backend.VerifyOwnershipAsync(
                lab with { Resources = create.Data with { VmId = Guid.NewGuid() } }, allowMissing: false);
            Assert.AreEqual(ApiErrorKind.NotFound, wrongGuid.ErrorKind);

            var wrongHome = await backend.VerifyOwnershipAsync(lab with { VmName = vmName + "-other" }, allowMissing: false);
            Assert.AreEqual(ApiErrorKind.NotFound, wrongHome.ErrorKind);
        }
        finally
        {
            if (create.Data is { } resources)
            {
                var destroy = await backend.DestroyVmAsync(resources.VmId);
                Assert.IsTrue(destroy.Success, "DestroyVmAsync failed: " + destroy.Error);
                var againDestroy = await backend.DestroyVmAsync(resources.VmId);
                Assert.IsTrue(againDestroy.Success, "DestroyVmAsync must be idempotent.");
            }

            var deleteDisk = await backend.DeleteDiskAsync(diff);
            Assert.IsTrue(deleteDisk.Success, "DeleteDiskAsync after destroy failed: " + deleteDisk.Error);
        }
    }
}
