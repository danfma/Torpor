---
title: "Arrays of value objects and of native enums bind through entries derived from the element's own conversion"
author: Agent
date: 2026-12-23
branch: feat/native-enum-array-parameters
id: l-61d09b73
scope: repo
status: active
replaces: l-bc2d5ef3
src: agent
---

## Decided
The value conversion registry derives the array and list entries from each element registration, so a hole resolves in the same place as the scalar. Arrays of native database enums bind through a binder method of their own, which the owner accepted on 2026-12-23.

## Tried and ruled out
A null native enum array bound as a string parameter typed with the array name: Npgsql rejects it, so the binder builds a string array parameter when the type name ends in []. Binding IReadOnlyList: Npgsql does not accept it even for Guid.

## Watch out
The PostgreSQL scenarios' shared mappings register two converters for the order id, so any hole of it there is ambiguous; a scenario that binds order ids builds its own factory.

In the code: src/Torpor/Conversion/Arrays/, IParameterBinder.AddArrayWithDatabaseType, NpgsqlParameterBinder.AddNullWithDatabaseType, NativeEnumBindingScenarios.
