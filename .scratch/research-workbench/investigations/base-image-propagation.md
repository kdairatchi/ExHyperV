# Base-image chain propagation investigation (R-05 follow-up)

**Status:** PENDING live verification. Filed as R-05 DoD task #6. Does
not gate R-05 closure.

## Question

Claude's source review claimed that destroying Lab A could silently
corrupt Lab B's differencing-disk chain when Lab B had parented its
VHDX off Lab A's live disk. ORACLE independent verification downgraded
this to PARTIALLY CONFIRMED: Hyper-V's file-lock behaviour under an
in-use parent-VHDX relationship is configuration-dependent and was
not reproduced inside the test surface.

R-05's landed controls (canonicalisation + `Paths.BaseImages` /
`ApprovedAlternativeBaseImages` bounds + reparse-point rejection +
header-and-size hash binding) close every attack path that does not
require a running Hyper-V host. That surface is the one this
investigation defers.

## Investigation plan

1. Construct two live labs under Hyper-V on the test host. Point
   Lab B's `baseImagePath` at Lab A's differencing-disk path directly
   (bypassing R-05's `Paths.BaseImages` gate by raw-editing the
   manifest; R-05 prevents this through the control plane, so any
   reproduction needs manual tampering).
2. Start both VMs.
3. Issue `research_lab_destroy` on Lab A while Lab B is running.
4. Observe: does Hyper-V refuse the operation? Does the destroy
   succeed and leave Lab B's chain stale? Does Lab B crash-stop?
5. Record observations here with the verified outcome.

## Outcome (to be filled in after live reproduction)

> No in-session observation yet. The Hyper-V backend mocks in the
> test suite do not model parent-VHDX lock semantics faithfully
> enough to substitute for a live reproduction.
>
> If the live reproduction demonstrates that Hyper-V refuses to
> delete an in-use parent: no severity revision needed; R-05's
> control-plane gates are sufficient.
>
> If the live reproduction demonstrates silent chain corruption or
> Lab B data loss: file a follow-up severity-escalation ticket and
> reopen R-05 to add a live cross-lab reference check before
> destroy.

## Why this does not block R-05 closure

R-05's acceptance criteria listed the investigation as DoD task #6
explicitly "does not gate R-05 close". All five regression tests
land green today. The control-plane protections landed are
independently valuable regardless of the live-host outcome. The
investigation feeds into a potential follow-up ticket, not R-05
itself.
