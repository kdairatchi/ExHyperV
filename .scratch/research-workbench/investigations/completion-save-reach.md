# Completion publication reachability

The MCP host registers ResearchCompletionStore as IResearchCompletionStore.
The production SaveAsync call is in ResearchAdapterRunner, reached through
research_run_execute. The runner builds the Completion from adapter phase
records and its terminal decision. The execution arguments supply a run
identity and an input path.

research_evidence_finalize reads the authoritative Completion and publishes
the evidence bundle. research_evidence_verify reads the bundle. The
registered MCP Research surface exposes no direct Completion save method.

The write-once invariant applies at the store boundary. The Completion store
and evidence finalizer share the process-local run transaction. Atomic
publication never overwrites an existing Completion across processes.
Ordering between independent processes writing the same bundle is outside
this qualification.
