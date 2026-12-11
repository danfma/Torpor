---
title: "Benchmark a reference change in the cloud before merging it: the suite's startup check catches broken cases"
author: Daniel
date: 2026-12-11
branch: fix/bench-parents-of-many
cost: { minutes: 1, tokens: 1002 }
id: l-a0a05f52
scope: repo
status: active
src: agent
touches:
  - benchmarks/Torpor.Benchmarks/Loading/TorporLoading.cs
---

## Decided
Every change that touches how associations load gets the cloud A/B before merge, even when CI is green, because CI never runs the benchmark suite's startup check that verifies each loading case against the seed.

## Watch out
#102 (Reference<T, TId>) was merged without its A/B. It changed the parents-of-many case to count references instead of loading customers, so the startup check failed ("Torpor returned 10 ... but the seed implies 120") and no benchmark could run on main until the fix in #116.

In the code: benchmarks/Torpor.Benchmarks/Loading/TorporLoading.cs, LoadingVerification.cs.
