# 0002 — Canonical research identity and ownership

Status: Accepted

Research operations receive a run or lab ID at the MCP boundary. Core uses a
shared resolver for the configured research root and checks that each loaded record
and its resource references belong to the resolved identity. This keeps
filesystem and backend targets consistent across services and gives later
transaction and finalization work a stable resource key.

## Decision

- New run and lab IDs use lowercase UUIDv7 D form. Existing simple IDs can
  use 1–64 lowercase ASCII characters, beginning with a letter or digit and
  then using letters, digits, periods, underscores or hyphens. Reject aliases
  and unsafe forms, including uppercase, trailing periods, consecutive
  periods, Windows device names, separators, streams and control characters.
  Accepted IDs retain their exact spelling.
- Resolve an ID to one direct child of the configured evidence or workspace
  root. Use the resolved identity and owned folder for run and lab persistence,
  Completion, and evidence operations. MCP Execute uses the same resolved
  evidence directory for output. Invalid caller IDs return
  `InvalidArgument` before lookup of the requested resource.
- The selected identity must match the ID in a loaded run or lab manifest.
  Enumeration admits canonical directory names only when the corresponding
  lookup loads a record with that same identity.
  Before operating on lab resources, compare the recorded VM name and
  differencing-disk path with the values derived by planning for that lab
  (`ExHyperV-Research-{id}` and `lab.vhdx` in the owned folder). A persisted
  identity or resource mismatch is treated as `NotFound` for the requested
  resource and prevents backend mutation.
- Provisioning records the Hyper-V VM GUID and the differencing disk's host
  file identity. Live operations check those identities and the VM's
  canonical configuration directory under the owned folder. Teardown
  unregisters by GUID, then the lab service checks ownership again before
  removing the disk and cleaning up the workspace. Older manifests remain
  readable. Live operations require a verified resource binding.
- The Completion store checks the record's run ID against the resolved run
  on save and load. A mismatched write returns `InvalidArgument` and a
  mismatched stored record returns `NotFound`. Finalization consumes an
  identity-bound Completion and checks it again before calling the writer.

## Consequences

Rejecting aliases keeps one spelling per key on Windows while preserving
existing lowercase IDs. Accepting caller-supplied paths would give callers
control over storage locations. Normalizing alternate spellings at each
boundary would require coordinating every lookup and key consumer. The
shared resolver keeps the policy in one place.

An owned folder establishes the lexical storage boundary. R-01 checks
links along the paths to research roots, manifests, and lab resources.
A configured UNC share is a filesystem anchor. The checks begin with its
first descendant because Windows does not provide file attributes for
the share itself.
Manifest-entry containment and traversal within evidence bundles have
separate acceptance gates. Host resource identity checks describe the
observed state at admission. Evidence checksums retain the meaning recorded
in [ADR 0001](0001-evidence-integrity-only-no-provenance.md).

This ADR records the accepted design. Implementation qualification is tracked
in [R-01](../../.scratch/research-workbench/remediation/R-01-canonical-id-and-ownership.md).
