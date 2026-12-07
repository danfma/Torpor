# Phase 7: Hosting — resumed review

- [x] Review the draft against the committed ADR; restore default scope validation.
- [x] Add and run missing tests, recording red evidence where behaviour needs fixing.
- [x] Finish the Generic Host sample and inspect lifecycle/ownership behaviour.
- [x] Repeat the scoped-to-singleton mutation with a successful mutated build and exact restoration.
- [x] Run all five final checks and inspect the package.

- [x] Read the phase plan, repository lessons, runtime ADRs, backend rules, package conventions and
  Native AOT script.
- [x] Decide the hosting package and lifecycle in ADR-0012 and commit the ADR alone.
- [x] Add failing hosting registration and lifecycle tests; preserve the exact red evidence.
- [x] Implement the Native-AOT-safe `Torpor.Hosting` package and options validation.
- [x] Adapt `Ordering.App` to the Microsoft Generic Host and scoped `ISession` consumption.
- [x] Run the scoped-to-singleton mutation, prove the source changed, build it, observe the test
  failure, restore it, and rebuild.
- [x] Run formatting, build, test, pack and Native AOT verification exactly as requested.
- [ ] Commit implementation changes after `trail check` and write the Phase 7 report.

## Review / results

- Red: `RegistersOneSessionFactoryForTheContainer` failed with `InvalidOperationException: No
  service for type 'Torpor.Sessions.SessionFactory' has been registered.` The scope and disposal
  tests failed with the corresponding missing `Torpor.Sessions.ISession` registration.
- Green: 24/24 hosting test cases pass across `net10.0` and `net11.0`.
- Mutation: changed `AddScoped<ISession>` to `AddSingleton<ISession>`, asserted the source changed,
  built with 0 warnings and 0 errors, and observed seven failures per target framework, including
  `RegistersTheSessionWithScopedLifetime`, `RegistersOneSessionPerScope`, and both disposal tests.
  Restored the source, rebuilt with 0 warnings and 0 errors, and returned to 24/24 passing. `git
  diff` contains no mutation.
- Final gates: formatting passed; Release no-incremental build passed with 0 warnings and 0 errors;
  solution tests passed 2,064 and skipped 170 of 2,234; pack produced `Torpor.Hosting` `.nupkg` and
  `.snupkg`; Native AOT passed 174/174 plus the Ordering walkthrough with 0 IL diagnostics.
- Package inspection confirms only `Torpor`, `Microsoft.Extensions.DependencyInjection.Abstractions`
  and `Microsoft.Extensions.Hosting.Abstractions` as `net10.0` dependencies. .NET 11's shared
  framework supplies the two abstractions, so NuGet correctly prunes them from that dependency group.
