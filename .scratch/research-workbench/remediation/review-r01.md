# R-01 independent standards and security review

**Final disposition.** R-01 is **VERIFIED**. See the
[fresh verification](#fresh-verification-of-the-feature-worktree) below
for the final implementation and the worklist for qualification results.

## Initial review

The earlier `feat/research-workbench` snapshot remained in REVIEW. The
following findings document the issues that prompted the final changes.

**Review scope.** Compared tracked source and tests with checkpoint
`50aa3b7eb14f1d43965857f1024ee73f2580875a` using
`git diff 50aa3b7e -- src`. Included the untracked resolver and identity
tests explicitly. There are no commits between the checkpoint and HEAD.
Two read-only reviews examined standards and security against R-01 and the
accepted design. `git diff --check 50aa3b7e -- src` reported no whitespace
errors. This pass used source inspection and recorded test evidence.
Five source or test files differ from the parallel Oracle worktree, so
the Oracle test results belong to its own snapshot.
[R-01 requirements](R-01-canonical-id-and-ownership.md) · [ADR 0002](../../../docs/adr/0002-canonical-research-identity-and-ownership.md)

## Standards

1. **Verification evidence gap.** R-01 asks for a counted filesystem
   probe seam. The fixture checks that a sentinel survives and that
   research roots remain empty. The test comment calls the fixture
   instrumented, but these assertions cannot observe a read or an
   existence probe. Record the actual coverage and demonstrate the
   zero-probe requirement with a recording seam for the relevant lookup.
   The mismatch fixtures now serialize real production records and
   exercise mismatch after successful decoding.
   [Ticket requirements](R-01-canonical-id-and-ownership.md) · [Identity tests](../../../src/ExHyperV.Core.Tests/Regression/Core/Research/ResearchIdentityTests.cs#L20)
2. **Maintainability observation.** Lab create and destroy reload a
   record via the shared guard and then resolve the same ID again.
   Both checks use the current policy. Keeping the bound identity with
   the record would reduce the chance of validation drifting as new
   callers are added. The mismatch formatter also documents only runs
   and labs and the `NotFound` return, although Completion uses it on
   an invalid write. These observations are separate from the
   qualification findings.
   [Lab create](../../../src/ExHyperV.Core/Research/Labs/ResearchLabService.cs#L79) · [Lab destroy](../../../src/ExHyperV.Core/Research/Labs/ResearchLabService.cs#L215) · [Identity formatter](../../../src/ExHyperV.Core/Research/Abstractions/ResearchIdentity.cs#L66) · [Completion save](../../../src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs#L28)

The scoped diff touches Core, MCP, and tests. No hard `AGENTS.md`
violation was identified. The added resolver and caller labels are
registered and the recorded diagnostics gate passed.
[Repository rules](../../../AGENTS.md) · [Diagnostic labels](../../../src/ExHyperV.Core/Infrastructure/Diagnostics/LogRecord.Labels.cs#L457)

## Security and specification

1. **Finding 3 and finding 4 — canonical spelling is incomplete.**
   The feature resolver permits trailing periods, which means Windows
   can treat distinct accepted IDs as the same folder. The resolver also
   always appends a separator to the normalized root. A drive or share
   root that retains its final separator can then fail the descendant
   check for a valid child. The Oracle worktree handles both conditions.
   Require the accepted spelling on the feature branch and demonstrate a
   valid ID under an already delimited root.
   [Feature resolver](../../../src/ExHyperV.Core/Research/Abstractions/ResearchIdentity.cs#L86)
2. **Finding 4 — physical ownership is still open on the feature
   branch.** The manifest guard correctly binds the stored VM name and
   differencing path and the destroy tests observe zero backend calls for
   mismatches. Lab load and write still rely on a lexical path. The
   worklist defers lab no-follow checks to R-03, whose listed paths
   cover evidence. Track responsibility for lab manifest, workspace,
   and disk access explicitly at the verification gate. The live
   backend resolves a VM by the validated name at call time. The
   name binding has no persisted Hyper-V VM ID to establish the
   identity of a same-name replacement.
   [Lab guard](../../../src/ExHyperV.Core/Research/Labs/ResearchLabService.cs#L264) · [Lab write](../../../src/ExHyperV.Core/Research/Labs/ResearchLabService.cs#L442) · [Backend lookup](../../../src/ExHyperV.Core/Research/Labs/DefaultLabHyperVBackend.cs#L76) · [R-03 scope](R-03-no-follow-bundle-inventory.md)
3. **Findings 3 and 4 — list coverage and mismatch outcomes are
   narrower than documented.** The run and lab list operations publish
   directory names based on manifest presence, without evaluating
   canonical spelling or record identity. The registered stdio
   regression covers 17 ID-taking requests in one test with one invalid
   spelling. Run plan and list behavior are outside that case. In
   finalization, the production Completion store rejects a persisted
   mismatch before the writer. The finalizer maps that store result to
   its generic Completion missing diagnostic. Document or test the
   intended list and public error contracts before claiming these cases.
   [Run list](../../../src/ExHyperV.Core/Research/Runs/ResearchRunService.cs#L104) · [Lab list](../../../src/ExHyperV.Core/Research/Labs/ResearchLabService.cs#L425) · [Registered routes test](../../../src/ExHyperV.Mcp.Tests/Hosting/TransportTests.cs#L58) · [Finalization](../../../src/ExHyperV.Core/Research/Runs/ResearchEvidenceService.cs#L77)

The direct lookup routes now share a resolver. Run and lab loads bind
the selected record, and Completion checks the owning run on save,
load, and finalization. These guards close the straightforward
caller-ID-to-path concatenation paths covered by the diff. Final
qualification depends on the findings above and the exact worktree
ORACLE verifies.

## Fresh verification of the feature worktree

The independent reviewer verified the implementation on
`feat/research-workbench` against `50aa3b7e`. The reviewer reproduced the
17-file source inventory SHA-256
`e43f276a3e84fb90aa214ac5db2e5d8438b00b2107243faf233cc3cef4555f64`
and found no remaining R-01 implementation blocker. The inventory uses
sorted `src/` paths, each paired with its raw Git blob ID using two
spaces, and joins the rows with LF and no trailing newline.

| Earlier gap | Independent verification |
|---|---|
| Windows spelling and roots | The resolver rejects trailing periods, reserved device names and noncanonical case. Drive roots retain their separator. The no-follow probe treats standard and extended UNC shares as anchors and inspects descendants in order. |
| Record and Completion identity | Direct lookups require the embedded identity to match. Finalization reports a Completion mismatch and stops before publication. MCP Execute uses the resolved run directory. |
| Lab resource ownership | Provisioning records the Hyper-V GUID and host file identity. Live admission checks the canonical VM home and the disk identity. Teardown unregisters by GUID and rechecks ownership before workspace cleanup. |
| Enumeration | Run and lab enumeration require a canonical directory name and a readable record with the same identity. |
| Rejection order and MCP reachability | Core test probes observe zero filesystem checks for invalid IDs and no descendant checks after a rejected ancestor. The registered stdio test calls all 18 ID-taking Research tools. |

The targeted runs passed 188 Core and 18 MCP cases. Seven Core cases
were skipped because live Hyper-V testing requires explicit opt-in and a
base VHDX. Deterministic backend tests exercised the ownership decision
for a valid binding, a wrong GUID, a wrong home, a case-only home mismatch
and a replaced disk. The opt-in test also checks the production WMI lookup
against a provisioned lab when enabled. See the
[worklist](README.md) for full-suite qualification and checkpoint parity.
