# Tenant ownership scans — unmeasured

Phase 6 column isolation adds two explicit CPU-only ownership scans:

- The per-statement autocommit stream preflight (`VerifyStreamOwnership`) visits the session's
  trackers and verifies live tenant-owned entries, including clean ones, before pending-write
  lookahead. Each stream statement repeats this **O(entries)** scan; it is not a flush and admits
  no collection members.
- The per-flush ownership scan verifies live tenant-owned entries, including clean entries and
  cascade-admitted ones. Verification progress is shared across cascade rounds; write selection
  and lookahead do not repeat ownership verification. Entry-table traversal visits tombstone slots
  too. The scan is **O(entries)**; final write-binding guards are separate.

Both costs are **unmeasured under JIT and Native AOT**. No benchmark was authorized or run for
this review round, and no throughput/allocation or non-regression claim is made. Generic ownership
policies specialize non-tenant validation away, but that is a structural observation, not a measured
performance result. Collection/back-reference scans have their own additional costs (note 0005).

Future measurements should vary tracker count, live/clean/tombstone entries, tenant/global mappings,
and repeated stream statements versus flushes, with one unchanged harness and predeclared runs.
See [ADR-0013](../adr/0013-multi-tenancy.md), Decisions 4 and 9 and Consequences.
