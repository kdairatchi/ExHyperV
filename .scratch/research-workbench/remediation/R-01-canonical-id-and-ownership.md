# R-01: Canonical run/lab identity and ownership policy

**Status.** VERIFIED. The accepted design is recorded in
[ADR 0002](../../../docs/adr/0002-canonical-research-identity-and-ownership.md).
The [independent R-01 review](review-r01.md) verified the final feature
source against checkpoint `50aa3b7e`. Full Core passed. Full MCP added
three passing cases and reproduced the same 11 failures with identical
diagnostics as the checkpoint. Live Hyper-V coverage remains opt-in.

**Source finding IDs.** Claude #3 (`ResearchRunService.cs:271`), Claude #4
(`ResearchLabService.cs:402`). ORACLE: both CONFIRMED · High · P0.

**Confirmed root cause.** Both subsystems concatenate the caller-supplied
run ID / lab ID into a storage root via `Path.Combine` with no
canonical-form check and no verification that the resolved path stays a
descendant of the configured root. `Path.Combine` on Windows discards
the left operand when the right is rooted or UNC-prefixed, and `..`
segments traverse normally. Loaded manifests are accepted without
checking that the embedded `RunId` / `LabId` matches the requested id,
so an unrelated manifest planted under the Evidence or Workspaces root
hydrates as the "owned" record for the request. Four run/evidence call
sites (`ResearchRunService.GetRunFolder/GetManifestPath` for all
Get/Transform/Write, `ResearchEvidenceService.ResolveBundleRoot`,
`ResearchCompletionStore.GetRunDirectory`, `ResearchRunTools.Execute`'s
independent bundle-root recombination) share the one run-ID guard
defect; `ResearchLabService.GetWorkspaceFolder` plus Destroy's
`Directory.Delete(workspace, recursive:true)` is the lab-ID instance of
the same policy gap. All reachable through the MCP tool surface because
`run_id` / `lab_id` are forwarded verbatim.

**Priority.** P0 (release gate).

**Dependencies.** None. Foundational — every later ticket that handles a
run or lab path uses this resolver.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchRunService.cs`
- `src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs`
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs`
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs`
- `src/ExHyperV.Mcp/Tools/ResearchRunTools.cs` (remove independent
  bundle-root recombination; delegate to the Core resolver)
- `src/ExHyperV.Mcp/Tools/ResearchEvidenceTools.cs` (delegate only)
- `src/ExHyperV.Mcp/Tools/ResearchLabTools.cs` (delegate only)
- New: one small Core helper (provisionally
  `src/ExHyperV.Core/Research/Abstractions/ResearchIdentity.cs`) that
  exposes `TryResolveRun(id, out …)` and `TryResolveLab(id, out …)`
  returning a typed, canonical record anchored at the trusted root.

**Acceptance criteria.**

- [x] A shared Core resolver accepts canonical caller IDs as defined by
      ADR 0002. It rejects Windows filename aliases, rooted paths, UNC
      and drive paths, and alternate streams. Accepted IDs resolve to a
      direct child of the configured evidence or workspace root.
- [x] The resolver is the only route to a run/lab path. Every call site
      listed under *Affected files* delegates to it before touching the
      filesystem. The MCP `ResearchRunTools.Execute` no longer
      recomputes a bundle root from the raw id.
- [x] When a manifest is loaded, the embedded `RunId` / `LabId` is
      compared to the resolver's canonical id and a mismatch returns a
      specific error (`run.identity.mismatch` /
      `lab.identity.mismatch`) before any mutating or deleting call.
- [x] Error surface preserves the existing MCP shape: invalid ids
      surface as `ApiErrorKind.InvalidArgument`; mismatches surface as
      `ApiErrorKind.NotFound` so attackers cannot enumerate existing
      planted manifests.
- [x] Completion save and load bind the embedded run ID. Finalization
      rejects an identity mismatch before invoking the evidence writer.
- [x] Run and lab enumeration publish only canonical directory names
      with a readable record bound to the same identity.
- [x] Live lab operations require the provisioned VM GUID, canonical
      VM configuration home, and bound differencing disk. Teardown
      unregisters by GUID and rechecks disk ownership before cleanup.

**Positive and negative controls.**

- **Positive (keep green):** existing happy-path tests continue to pass
  with the real ids. Ok cases named by ORACLE —
  `Run_plan_generates_uuidv7`, successful plan→start→complete,
  successful lab plan→create→destroy on a freshly-planned lab, ordinary
  `research_run_get` / `research_evidence_verify` with a readable owned
  bundle — all retain their outcomes.
- **Negative:** rejection must happen **before** any filesystem access.
  The regression spy must observe zero opens for the rejected input,
  including no `File.Exists` probe outside the root.

**Regression test requirements (write before implementation).** Red
tests added at the Core service seam (not MCP), with an
`IResearchPathProbe` spy injected to count every path access:

1. `Resolver_RejectsRelativeTraversal_ForRunAndLab` — inputs
   `..\\..\\x`, `..%2f..%2fx`, `foo/../bar`. Assert `InvalidArgument`
   and `probe.AccessCount == 0`.
2. `Resolver_RejectsAbsoluteAndUnc_ForRunAndLab` — inputs
   `C:\\attacker\\run`, `\\\\server\\share\\run`,
   `\\\\?\\C:\\x\\run`. Assert `InvalidArgument` and zero probe
   accesses.
3. `Resolver_RejectsNonCanonicalCasing_WhenPolicyRequiresUuidV7` —
   lower-case UUID vs upper-case variants map to the same resource
   key; non-canonical form is rejected.
4. `Resolver_RejectsIdentityMismatch_WhenManifestEmbedsDifferentId` —
   plant a run.json whose `RunId` differs from the requested id;
   assert `NotFound` before hydrating a record for the caller or
   taking action on it.
5. `RegisteredResearchToolsRejectNonCanonicalIds` — cover all 18
   registered ID-taking routes. The Core and MCP boundary checks must
   reject before any filesystem lookup or backend operation.
6. **Negative control:** `Resolver_AcceptsValidCanonicalId_ReturnsOwnedPath`
   — a valid UUID v7 resolves and reads the owned manifest.

**Verification procedure.**

1. Confirm red tests fail against the current head before any
   production change.
2. Implement the resolver and migrate call sites one at a time;
   regression stays green at each step.
3. Re-run `AllDiagnosticCallSitesResolveToRegisteredLabelsWithoutSilentOtherFallback`
   and the full Core suite — totals must remain 1904/1874/0/30 or
   better.
4. Inspect the diff: only the files listed above are modified; no
   unrelated resx, Tokens.json, or ExHyperV.WoW surface changes.

**Definition of done.**

- All 6 regression tests above pass.
- Every call site in *Affected files* goes through the resolver.
- Full Core suite green; MCP suite unchanged from pre-R-01 baseline.
- Checkpoint `50aa3b7e` still reachable; diagnostic-label fix on top of
  this work unchanged.
- No new `ApiResponse.Fail` label registrations required; if any are,
  they are added to `LogRecord.Labels.cs` in the same change.
