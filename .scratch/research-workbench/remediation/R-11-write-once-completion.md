# R-11: Write-once completion publication

**Source finding IDs.** Claude #7 (`ResearchCompletionStore.cs:44`).
ORACLE: **PARTIALLY CONFIRMED** · High · Medium · P1.

**Verified portion.** `SaveAsync` serializes a sidecar, deletes any
existing `completion.json`, then moves the sidecar into place with
no idempotency guard and no coordination with the evidence bundle
commit marker. A delete + move also leaves a brief gap if
publication fails between the two steps. ADR-0001 scopes this
subsystem to evidence integrity only; the current behaviour permits
a repeat save to replace the authoritative completion.

**Investigation requirement (not fix).** ORACLE notes the only
production save caller found is the runner itself; a caller-
controlled replacement payload reaching this store through a
registered MCP tool is **not established**. Concurrent same-process
execution is already serialised by `executionClaims`. The ticket
therefore applies a defence-in-depth write-once control at the
store boundary without claiming a specific exploitable path through
MCP. Multi-process access to a shared root is out of scope and is
noted as a follow-up investigation only.

**Status.** VERIFIED by independent review. The final focused publication and transaction run passed 43 tests with no failures or skips. The caller survey is recorded in [Completion publication reachability](../investigations/completion-save-reach.md).

**Priority.** P1.

**Dependencies.** R-01 (canonical run id = exclusive key), R-07
(atomic publish).

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Runs/ResearchCompletionStore.cs` —
  `SaveAsync` publication semantics.

**Acceptance criteria.**

- [ ] `SaveAsync` uses `File.Open` with `FileMode.CreateNew` (or an
      equivalent exclusive open) when writing the staging sidecar,
      then atomic move into place without a prior delete.
- [ ] A second `SaveAsync` for the same run returns an explicit
      conflict error (`completion.alreadyPublished`) and does **not**
      overwrite the existing file.
- [ ] A `SaveAsync` that observes the evidence-bundle commit marker
      already present returns the same conflict error.
- [ ] Publication failure cleans up the staging file and leaves no
      gap where the file is absent.
- [ ] All existing finalization guards (`Finalize_WithNoPersistedCompletion_IsRefused`,
      `Finalize_WhenAlreadyCommitted_RefusesWithoutOverwriting_...`)
      continue to hold.

**Positive and negative controls.**

- **Positive:** `Execute_OnSuccess_PersistsCompletionForLaterFinalize`
  keeps its assertion; terminal persistence still happens.
- **Negative:** no MCP tool is added that writes completion
  directly.

**Regression test requirements (write before implementation).**

1. `CompletionStore_SecondSaveSameRun_IsRefused_PriorRemainsIntact`
   — attempt to overwrite with a different payload; expect
   `completion.alreadyPublished`; `GetAsync` returns the original
   bytes.
2. `CompletionStore_SaveAfterEvidenceCommitted_IsRefused` — commit
   marker already exists; second save refused.
3. `CompletionStore_PublicationFailure_LeavesNoGap_AndNoStagingResidue`
   — inject a move failure; file either absent (never published) or
   the original; no `.writing` residue.
4. `CompletionStore_ParallelSaveSameRun_OnlyOneWins` — two parallel
   calls; only one succeeds (publishes), the other refuses.
5. **Negative control:** `CompletionStore_FirstSaveOnEmptyRun_Succeeds`
   — happy path untouched.
6. **Investigation task** (does not gate R-11): survey whether any
   MCP call path other than the runner reaches `SaveAsync`. Record
   findings under `.scratch/research-workbench/investigations/
   completion-save-reach.md`.

**Verification procedure.**

1. Red tests 1–4 fail against head.
2. Implement write-once + commit-marker coordination; tests go
   green; existing evidence-service tests stay green.
3. Full Core suite totals unchanged.

**Definition of done.**

- Five tests pass; investigation note filed.
- `completion.alreadyPublished` is a registered diagnostic label.
