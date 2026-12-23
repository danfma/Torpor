---
title: "Arrays of value objects bind through entries derived from the element's own conversion, and native enum arrays wait for a new binder method"
author: Agent
date: 2026-12-23
branch: fix/typed-id-array-parameters
cost: { minutes: 14, tokens: 276244 }
id: l-bc2d5ef3
scope: repo
status: active
src: agent
touches:
  - tests/Torpor.Npgsql.Scenarios/NativeSql/NativeSqlTypedArrayScenarios.cs
  - tests/Torpor.Tests/Conversion/ArrayBindingTests.cs
  - docs/adr/0006-query-runtime-contract.md
  - docs/guide/queries.md
  - src/Torpor/Conversion/Arrays/ArrayConversion.cs
  - src/Torpor/Conversion/Arrays/ClassElements.cs
  - src/Torpor/Conversion/Arrays/CollectionConversions.cs
  - src/Torpor/Conversion/Arrays/ConvertedElements.cs
  - src/Torpor/Conversion/Arrays/ElementArray.cs
  - src/Torpor/Conversion/Arrays/ListConversion.cs
---

## Decided
The value conversion registry derives the array and list entries from each element registration, so a hole resolves in the same place as the scalar. Arrays of native database enums are refused with a Torpor error: typing them needs a new public binder method, which needs the owner's approval.

## Tried and ruled out
Typing a null native enum array with the existing typed-NULL call and an array type name: Npgsql rejects it, because that call builds a string parameter. Binding IReadOnlyList: Npgsql does not accept it even for Guid.

## Watch out
The PostgreSQL scenarios' shared mappings register two converters for the order id, so any hole of it there is ambiguous; a scenario that binds order ids builds its own factory.

In the code: src/Torpor/Conversion/Arrays/, ValueConversionsBuilder.Build, ScenarioMappings.AddTo, IParameterBinder.AddWithDatabaseType.
