# R-15: Release-evidence qualification sprint

**Source finding IDs.** ORACLE plan section 6 (not a source-code
finding). Also covers the 11 pre-existing MCP failures recorded in
`HANDOFF.md` §6 that `mattpocock-skills:diagnosing-bugs` was
assigned to triage.

**Confirmed root cause.** None — this ticket is a qualification
gate, not a code change. It runs after R-01…R-14 are green and
produces the evidence needed to close Issue 10.

**Priority.** P0 (gates merge, not risk).

**Dependencies.** R-01, R-02, R-03, R-04, R-05, R-06, R-07, R-08,
R-09, R-10, R-11, R-12, R-13, R-14 all VERIFIED.

**Affected files.** None in production. Adds:
- `.scratch/research-workbench/qualification/core-full.log`
- `.scratch/research-workbench/qualification/mcp-full.log`
- `.scratch/research-workbench/qualification/windows-opt-in.log`
- `.scratch/research-workbench/qualification/mcp-failure-attribution.md`

**Acceptance criteria.**

- [ ] Core full suite: `1904 total / 1874+ passed / 0 failed / 30
      skipped` or better. Every skip is attributed to a host /
      capability gate, not to R-01…R-14 work.
- [ ] MCP full suite: the 11 historical failures are either fixed
      by R-01…R-14 side effects or are explicitly attributed with
      root cause in `mcp-failure-attribution.md` and triaged to
      their own tickets before release.
- [ ] Windows opt-in integration suite is run on an elevated host
      and attached; any `Inconclusive` cases are labelled with the
      specific host capability missing.
- [ ] Both MCP access modes (read + management) are exercised at
      least once against the registered research toolset in a smoke
      test that confirms the new preflight + identity gates are
      effective.
- [ ] Skips are **not** counted as pass in any summary.

**Positive and negative controls.**

- **Positive:** every red test written for R-01…R-14 is green
  individually and in aggregate.
- **Negative:** no test was weakened, suppressed, or had its
  hashes rewritten to silence failures (verified by `git log` of
  the R-01…R-14 implementation branches and a scan of the test
  file diffs).

**Regression test requirements.** None new — this ticket **runs**
tests and produces attribution notes.

**Verification procedure.**

1. On a clean worktree with every R-01…R-14 verified, execute:
   ```sh
   dotnet test src/ExHyperV.Core.Tests/ExHyperV.Core.Tests.csproj -c Debug --nologo 2>&1 | tee .scratch/research-workbench/qualification/core-full.log
   dotnet test src/ExHyperV.Mcp.Tests/ExHyperV.Mcp.Tests.csproj -c Debug --nologo 2>&1 | tee .scratch/research-workbench/qualification/mcp-full.log
   ```
2. If an elevated host is available, run
   `src/ExHyperV.Core.Tests/Scripts/Test-Core.ps1 -Suite Windows`
   and capture.
3. Attribute every MCP failure in the log to either (a) fixed by
   R-01…R-14, (b) specific pre-existing cause, or (c) new
   regression — the third category blocks close.
4. Attribution note signed off by the implementing agent with a
   diff-citation per failure.

**Definition of done.**

- All four logs attached.
- `mcp-failure-attribution.md` lists each of the 11 historical
  failures with evidence and ticket pointer (or green ✓ if fixed).
- No new regression in Core or MCP.
- Issue 10 remains open until the user says otherwise — this
  ticket does not close it.
