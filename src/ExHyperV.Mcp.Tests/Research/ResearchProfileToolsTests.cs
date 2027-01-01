using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ExHyperV.Mcp.Hosting;
using ExHyperV.Mcp.Tools;
using ExHyperV.Research;
using ExHyperV.Tools;
using ModelContextProtocol.Protocol;

namespace ExHyperV.Mcp.Tests.Research;

/// <summary>
/// R-06 (fourth slice, Correction 3 regression pin). Exercises the REAL
/// <see cref="ResearchProfileTools.Get"/> — not a test-side shim — to
/// prove the overlay-aware re-validation wired in its body is actually
/// invoked. ORACLE flagged the Core-side shim in
/// <c>ResearchSettingsEnforcementTests</c> as a drift-silent coverage
/// gap: a future regression that removes the <c>LoadAsync</c> call from
/// the production <c>Get</c> would still pass the Core-side test
/// because that test uses its own wrapper. This file closes the gap.
/// </summary>
[TestClass]
public sealed class ResearchProfileToolsTests
{
    private string root = string.Empty;
    private ResearchSettings defaults = ResearchSettings.Default;

    [TestInitialize]
    public void CreateIsolatedRoot()
    {
        root = Path.Combine(Path.GetTempPath(), "ExHyperV-McpProfileTools", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        defaults = ResearchSettings.Default with
        {
            Paths = PathConfig.Default with
            {
                OverlaySafetyPolicy = Path.Combine(root, "safety.json"),
                OverlayLimitPolicy = Path.Combine(root, "limit-policy.json"),
                OverlayAllowedValues = Path.Combine(root, "allowed.json"),
            },
        };
    }

    [TestCleanup]
    public void RemoveIsolatedRoot()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* best-effort */ }
    }

    /// <summary>
    /// Direct production-method regression for Correction 3: invoking
    /// the real <see cref="ResearchProfileTools.Get"/> must observe
    /// overlay writes between calls without a process restart. Baseline
    /// fails, overlay write demotes the gate to Skipped and the next
    /// call succeeds, overlay removal re-enables the gate.
    /// </summary>
    [TestMethod]
    public async Task Get_ObservesOverlayWrites_WithoutProcessRestart_OnRealTool()
    {
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        StubProfileStore store = new();
        ProfileResolver resolver = new(store, defaults);
        var tools = new ResearchProfileTools(store, resolver, settingsService);

        // Baseline: failing fixture (MemoryMiB=256 < global floor 512)
        // trips profile.resources.memoryMiB.range at default Error
        // severity — the real Get must return IsError.
        CallToolResult baseline = await tools.Get("fixture", CancellationToken.None);
        Assert.IsTrue(baseline.IsError == true,
            "Baseline: real ResearchProfileTools.Get must surface the validator error for the failing fixture.");
        var baselineNormalized = ToolReply.Normalize(baseline);
        string baselineMessage = baselineNormalized.StructuredContent!.Value.GetProperty("error").GetProperty("message").GetString() ?? string.Empty;
        StringAssert.Contains(baselineMessage, "profile.resources.memoryMiB.range",
            "Baseline failure must cite the range code.");

        // Overlay demotes range to Skipped. The next call to the SAME
        // tools instance must observe the overlay without a process
        // restart — proving the accessor-backed re-validation in the
        // real Get is genuinely invoked.
        ApiResponse<SettingsLoadResult> demote = await settingsService.SetSafetyOverrideAsync(
            "profile.resources.memoryMiB.range", ValidationSeverity.Skipped);
        Assert.IsTrue(demote.Success, demote.Error);

        CallToolResult afterDemote = await tools.Get("fixture", CancellationToken.None);
        Assert.IsTrue(afterDemote.IsError != true,
            "After the Skipped overlay lands, the real Get must re-validate cleanly against effective settings.");

        // Remove the overlay — the gate fires again on the next call.
        ApiResponse<SettingsLoadResult> remove = await settingsService.RemoveSafetyOverrideAsync("profile.resources.memoryMiB.range");
        Assert.IsTrue(remove.Success, remove.Error);

        CallToolResult afterRemove = await tools.Get("fixture", CancellationToken.None);
        Assert.IsTrue(afterRemove.IsError == true,
            "Removing the overlay must re-enable the gate on the next call without a process restart.");
        var removeNormalized = ToolReply.Normalize(afterRemove);
        string removeMessage = removeNormalized.StructuredContent!.Value.GetProperty("error").GetProperty("message").GetString() ?? string.Empty;
        StringAssert.Contains(removeMessage, "profile.resources.memoryMiB.range",
            "After removal, the real Get must fail with the range code again.");
    }

    /// <summary>
    /// Regression against the drift ORACLE named: if a future change
    /// silently removes the <c>settingsService.LoadAsync</c> call from
    /// <see cref="ResearchProfileTools.Get"/>, this test must go red.
    /// The shape of the check — overlay write between two calls flips
    /// the IsError outcome — only passes when the real Get actually
    /// consults the service between calls, not when it captures
    /// settings at construction.
    /// </summary>
    [TestMethod]
    public async Task Get_DoesNotCaptureSettingsAtConstruction_ReadsPerCall()
    {
        IResearchSettingsService settingsService = new ResearchSettingsService(defaults);
        StubProfileStore store = new();
        ProfileResolver resolver = new(store, defaults);

        // Write the overlay BEFORE constructing the tool. A constructor
        // that captures settings once would lock this in. The tool must
        // read per call, so the next steps override behaviour.
        ApiResponse<SettingsLoadResult> preDemote = await settingsService.SetSafetyOverrideAsync(
            "profile.resources.memoryMiB.range", ValidationSeverity.Skipped);
        Assert.IsTrue(preDemote.Success, preDemote.Error);

        var tools = new ResearchProfileTools(store, resolver, settingsService);

        CallToolResult firstCall = await tools.Get("fixture", CancellationToken.None);
        Assert.IsTrue(firstCall.IsError != true,
            "With the Skipped overlay already in place, the first Get must succeed.");

        // Remove overlay AFTER tool construction. A tool that captured
        // settings at construction would still use the Skipped overrides.
        // The production Get must see the removal and fail.
        ApiResponse<SettingsLoadResult> remove = await settingsService.RemoveSafetyOverrideAsync("profile.resources.memoryMiB.range");
        Assert.IsTrue(remove.Success, remove.Error);

        CallToolResult secondCall = await tools.Get("fixture", CancellationToken.None);
        Assert.IsTrue(secondCall.IsError == true,
            "After overlay removal, the same tool instance must surface the gate — proves per-call LoadAsync wiring.");
    }

    /// <summary>
    /// Minimal profile store for the real tool. Always returns the
    /// failing fixture (MemoryMiB=256); severity is decided by effective
    /// settings at validation time.
    /// </summary>
    private sealed class StubProfileStore : IResearchProfileStore
    {
        public IReadOnlyList<string> ListIds() => ["fixture"];

        public Task<ApiResponse<Profile>> GetAsync(string id, CancellationToken cancellationToken = default)
            => Task.FromResult(id == "fixture"
                ? ApiResponse<Profile>.Ok(Fixture())
                : ApiResponse<Profile>.Fail("notFound", kind: ApiErrorKind.NotFound));

        public Task<ApiResponse<Profile>> LoadAsync(Stream source, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<ApiResponse<System.Text.Json.Nodes.JsonObject>> LoadRawAsync(string id, CancellationToken cancellationToken = default)
        {
            if (id != "fixture")
                return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Fail("notFound", kind: ApiErrorKind.NotFound));
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(Fixture(), ProfileJsonContext.Default.Profile);
            var obj = (System.Text.Json.Nodes.JsonObject)System.Text.Json.Nodes.JsonNode.Parse(bytes)!;
            return Task.FromResult(ApiResponse<System.Text.Json.Nodes.JsonObject>.Ok(obj));
        }

        public ApiResponse<Profile> Validate(Profile profile) => Validate(profile, ResearchSettings.Default);

        public ApiResponse<Profile> Validate(Profile profile, ResearchSettings settings)
        {
            var findings = ValidateAll(profile, settings);
            int errorCount = findings.Count(f => f.Severity == ValidationSeverity.Error);
            if (errorCount == 0) return ApiResponse<Profile>.Ok(profile);
            var first = findings.First(f => f.Severity == ValidationSeverity.Error);
            return ApiResponse<Profile>.Fail(
                errorCount == 1 ? $"{first.Code}: {first.Message}" : $"{first.Code}: {first.Message} (+{errorCount - 1} more)",
                kind: ApiErrorKind.InvalidArgument);
        }

        public IReadOnlyList<ProfileValidationFinding> ValidateAll(Profile profile, ResearchSettings? settings = null)
            => new ProfileLoader().ValidateAll(profile, settings);

        private static Profile Fixture() => new()
        {
            SchemaVersion = "0.1.0",
            Id = "fixture",
            Revision = 1,
            Name = "R-06 Mcp Fixture",
            OsFamily = "windows",
            Isolation = new ProfileIsolation { Mode = "offline", ScopeRequired = false },
            BaseImage = new ProfileBaseImage { Id = "img", Version = "1.0.0", Sha256 = new string('0', 64) },
            Resources = new ProfileResources { Vcpu = 2, MemoryMiB = 256, DiskGiB = 40 },
            Integration = new ProfileIntegration { Clipboard = false, Usb = false, HostMounts = [], Passthrough = [], EnhancedSession = false },
            Confirmations = [],
            Tools = [new ProfileTool { Adapter = "noop", Version = "1.0.0", Side = "host" }],
            Steps = [new ProfileStep { Id = "s", Type = "preflight" }],
            Evidence = new ProfileEvidence { RetentionDays = 30 },
        };
    }
}
