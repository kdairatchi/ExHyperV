# 12 — Manual handoff descriptors for WinDbg/cdb and ProcDump (T12)

Status: needs-triage
Type: task
Slice: 1c
Original ID: T12
Blocked by: 10
Size: S

## Outcome

Two manual-side adapters that do **not** execute anything. Each emits an
`AdapterRunResult` whose artifact is a `handoff.json` descriptor with:

- `tool.id`, `tool.version`
- `command`: full command line the researcher should run inside the VM
- `attach`: for WinDbg, kernel-serial / kdnet / user-mode settings; for
  ProcDump, which switches (e.g. `-ma -e -t <pid>`)
- `expectedOutputs`: file names/types the researcher should put into
  `evidence\<runId>\artifacts\` before calling `research_evidence_collect`.
- `notesTemplate`: markdown skeleton with "what crashed", "exact repro
  steps", "observations" sections.

`claimType = ClaimType.Observation` for ProcDump; `Hypothesis` for WinDbg
(a debugging session usually produces hypotheses, not confirmed facts).

## Files to touch

New under `src/ExHyperV.Core/Research/Adapters/`:

- `ProcDump/ProcDumpManualAdapter.cs`
- `WinDbgCdb/WinDbgCdbManualAdapter.cs`

Update `src/ExHyperV.Mcp/Tools/ResearchTools.cs` — `research_run_start`
with `tool = "procdump-manual"` or `"windbg-cdb-manual"` returns the
descriptor and transitions the run to `Status = WaitingOnResearcher`.

Tests at `src/ExHyperV.Core.Tests/Research/Adapters/`:

- `ProcDumpManualAdapterTests.cs` — descriptor content snapshot.
- `WinDbgCdbManualAdapterTests.cs` — descriptor content snapshot; kernel
  vs user-mode command variations.

## Test expectations

- No process is started. No binary is downloaded. The adapters are pure
  text producers.
- Descriptor includes the SHA-256 and signer identity of the expected
  binary (Microsoft-signed Sysinternals ProcDump; Microsoft-signed
  Debugging Tools for Windows). The researcher is responsible for
  installing them inside the VM.

## Notes

- Sysinternals and Debugging Tools EULAs are referenced in the
  descriptor's `license` field so the researcher sees them.
- A later effort adds non-manual (guest-automated) versions behind an
  explicit opt-in.
