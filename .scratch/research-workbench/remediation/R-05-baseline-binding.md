# R-05: Baseline image ownership and identity binding

**Source finding IDs.** Claude #5 (`ResearchLabService.cs:44`). ORACLE:
**PARTIALLY CONFIRMED** · Medium · P1.

**Verified portion.** `PlanAsync` accepts `baseImagePath` as any
non-empty string and persists it raw into the manifest. No
canonicalisation, no reparse-point reject, no `.vhdx` extension check,
no bound to a configured `Paths.BaseImages` root, no hash/identity
binding to the profile's pinned baseline. `DefaultLabHyperVBackend`
will then parent a differencing VHDX off whatever it is given. The
preflight evaluator's current base-image check verifies readability,
not image identity.

**Investigation requirement (not fix).** Claude's claim that this
"writes propagate through the chain" and that destroying Lab A
"silently corrupts B's disk chain and forfeits any evidence captured
in B" is **not established** by ORACLE — Hyper-V's own file locks and
backend acceptance behaviour under this scenario are configuration-
dependent. The ticket therefore adds controls for the verified
portion only and files an investigation task for the propagation and
deletion-under-lock claims before escalating severity.

**Priority.** P1 (required for qualification after R-01, R-04).

**Dependencies.** R-01 (identity primitives), R-04 (gate the control
plane). R-06 supplies effective policy for the configured base-image
root.

**Affected files (planning only — do not edit yet).**
- `src/ExHyperV.Core/Research/Labs/ResearchLabService.cs`
  (`PlanAsync`, `CreateAsync`).
- `src/ExHyperV.Core/Research/Preflight/ResearchPreflightService.cs`
  (extend base-image check to identity).
- `src/ExHyperV.Core/Research/Abstractions/PathConfig.cs`
  (configured `BaseImages` root).

**Acceptance criteria.**

- [ ] `baseImagePath` is canonicalised with `Path.GetFullPath`, must
      end in `.vhdx`, must be a descendant of `Paths.BaseImages`, must
      not be a reparse-point file, and must exist and be readable.
- [ ] A disk belonging to a disposable workspace (any descendant of
      `Paths.Workspaces`) is refused as a parent.
- [ ] Preflight computes the SHA-256 of the base image header + size
      (not full-file hash, to preserve speed) and binds the result to
      the plan. The bound value is re-checked at create time; mismatch
      fails closed.
- [ ] Documented, non-regressive support for researcher-supplied
      baselines configured under a *separate* approved alternative
      root is retained — the gate accepts any image under
      `Paths.BaseImages` **or** `Paths.ApprovedAlternativeBaseImages`
      (if configured).

**Positive and negative controls.**

- **Positive:** `ResearchLabServiceTests` happy path with the existing
  pinned test base image continues to succeed.
- **Negative:** attempt to plan with a base image path under
  `Paths.Workspaces` (another lab's disk) — refused, zero
  provisioning calls.

**Regression test requirements (write before implementation).**

1. `Plan_RejectsBaseImageOutsideConfiguredRoot` — ad-hoc absolute
   path.
2. `Plan_RejectsBaseImageUnderWorkspacesRoot` — another lab's VHDX.
3. `Plan_RejectsBaseImageWithWrongExtension` — `foo.iso`.
4. `Plan_RejectsBaseImageThatIsAReparsePoint` — symlink to an
   external VHDX.
5. `Create_FailsClosed_WhenPinnedBaseImageHashMismatchAtCreateTime` —
   plan captured hash H0, image bytes changed to H1 by create time;
   expect refusal.
6. **Investigation task** (does *not* gate R-05 close; filed as a
   follow-up under `.scratch/research-workbench/investigations/`):
   confirm or refute whether Hyper-V actually chains an in-use VHDX
   from another running lab as a parent, and whether its file locks
   permit deleting the parent while the child is live. Attach the
   result to the ticket before close.

**Verification procedure.**

1. Red tests 1–5 fail on current head.
2. Implement canonicalisation + bounds + identity binding; all five
   go green.
3. Investigation task #6 produces a note (file link in DoD below);
   its outcome may raise severity in a follow-up ticket but does not
   alter R-05's acceptance criteria.
4. Full suite totals unchanged.

**Definition of done.**

- Five new tests pass.
- Investigation note filed under
  `.scratch/research-workbench/investigations/base-image-propagation.md`
  with either "no propagation observed" or a revised severity
  proposal.
- No existing security control relaxed (preflight readability check
  retained alongside the new identity check).
