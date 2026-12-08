2026-12-08 slice 1 (NH reference) delegated; starting slice 2 (mapping DSL+generator)
2026-12-08 slices 1-2 committed and pushed (NH reference, DSL+TORP0045-47). next: slice 3 shape/statements/dialect
2026-12-08 slice 3 (sql shape/statements/dialect) pushed. next: slice 4 runtime
2026-12-08 slice 4 (runtime reads RETURNING) pushed. next: slice 5 emit generated version + fake tests
2026-12-08 slice 5 (emit generated version, fakes + tests) pushed. next: slice 6 PostgreSQL scenarios JIT+AOT
2026-12-08 slice 6 (PG scenarios JIT+AOT) pushed. next: slice 7 sample Customer xmin, then docs, reviews
2026-12-08 slices 7-8 (sample customer, docs) pushed. next: reviews (backend, architecture, blind), final verification, REPORT
2026-12-08 review fixes pushed; round-2 blind review next, then final verification and REPORT
2026-12-08 round-2 review fixes pushed; running final verification
2026-12-08 DONE: final verification green, REPORT.md written
