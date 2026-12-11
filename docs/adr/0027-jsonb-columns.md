# ADR-0027: JSONB columns through System.Text.Json source generation

- **Status:** Proposed; implemented with the recommended defaults (2026-12-11).
- **Date:** 2026-12-10, amended 2026-12-11 (rebuilt on ADR-0021's conversion model)
- **Amends:** ADR-0002 (column storage), ADR-0006 Decision 5 (registered conversions),
  and ADR-0025 (dirty checking). It builds on ADR-0021 Decision 2 (database-typed binding).

## Context

The first user stores documents as PostgreSQL `jsonb`. Today it writes text with a
`::jsonb` cast and reads with `::text`. Torpor must do this without reflection-based
serialization. The application supplies System.Text.Json source-generated metadata.

The survey at `07d038f` found `ColumnMapping.ConvertedBy`, `MappingReader`,
`ColumnBinding`, `ColumnReadExpression`, `PersistenceEmitter`, `MappingCatalog`,
and `ValueConversions`. Entity snapshots currently retain CLR values, compared with
`EqualityComparer<T>.Default`. That would miss an in-place edit of a document retained
by reference. DTO readers and native SQL holes use the factory's conversion registry,
not the entity's column reader.

ADR-0021 (enum mappings, #80) added `IParameterBinder.AddWithDatabaseType` and
`AddNullWithDatabaseType`, the polymorphic generator model `ColumnConversion` (a named
converter or a generated enum storage) and a registration claim keyed by storage. This ADR
reuses all three. It adds no JSON-specific binder port.

Three facts were measured against PostgreSQL 18 with Npgsql 11.0.0 on a plain
`NpgsqlSlimDataSourceBuilder` (no `EnableDynamicJson`, no plugin):

- A `string` parameter with `DataTypeName = "jsonb"` works for INSERT, UPDATE, a typed
  NULL, and a batch command. It is read back with `GetString` and `GetFieldValue<string>`.
  `NpgsqlDbType.Jsonb` also works, so no special case for the built-in name is needed.
- A `string` parameter without a type is refused by PostgreSQL (`42804`: column is of
  type `jsonb` but expression is of type `text`).
- PostgreSQL normalizes the text it stores (spacing, key order, duplicate keys). The text
  read back is therefore never the text written. Dirty checking must not compare it.

## Decisions

1. Add `AsJsonb` to the mapping DSL as two extension methods in
   `Torpor.Mapping.JsonbColumnMapping`:
   `AsJsonb<TDocument>(this ColumnMapping<TDocument>, JsonTypeInfo<TDocument>)` and, for a
   nullable struct, `AsJsonb<TDocument>(this ColumnMapping<TDocument?>, JsonTypeInfo<TDocument>)`
   where `TDocument : struct`. The first has no constraint on purpose: it then accepts a
   nullable reference field with metadata of the non-nullable type, without a warning.
   An instance method does not: it warns (CS8714, CS8620) on `ColumnMapping<Settings?>`.
   The existing DSL spells the mapping as
   `Property(x => x.Settings).Column("settings").AsJsonb(AppJsonContext.Default.Settings)`.
   `Field<T>("_settings")` works too. It is a column modifier: it is valid on `Property` and
   `Field` members only. `Id` and `TenantId` also return `ColumnMapping`, so the call
   compiles there, and the generator refuses it (TORP0120). `Version` returns another
   type, so the call does not compile. `AsJson` is deferred.
2. The metadata argument is read from syntax, because the metadata is generated and
   source generators do not see each other's output. Accepted forms:
   a `Context.Default.Member` chain, where the leading segments bind to a type that
   derives from `JsonSerializerContext` (the declared part of a partial context already
   names its base type) and the rest is exactly `Default` and one identifier; or any
   expression that binds to a static field or property of type `JsonTypeInfo<T>` that
   generated code can see. The generator emits the type name qualified with `global::`.
   It never executes the expression. When the expression binds, `T` must be the
   document type, else TORP0121. When it does not bind (the generated member), the C#
   compiler checks it against the DSL signature and the generated code. Instance members,
   locals, calls and every other shape are refused (TORP0121). The generator does not
   rely on `JsonSerializableAttribute` to accept a member: the compiler checks the final
   member. It reads the attributes of the context only to refuse a member it can name:
   the member an attribute names with `TypeInfoPropertyName`, or the name System.Text.Json
   derives from a plain type or a `Nullable<T>` (`Pin`, `NullablePin`), must be the
   document type's, else TORP0121. That refuses `Context.Default.NullablePin` on a `Pin?`
   field before it reaches generated code, which could not compile it (the document of a
   `Pin?` field is `Pin`). A member no attribute names is left to the compiler.
3. JSONB is explicit column storage, not an application converter. The provider value is
   a serialized `string`. Every serialization and deserialization calls an overload taking
   `JsonTypeInfo<T>`. No reflection-based overload, `EnableDynamicJson`, or driver JSON
   plugin is used. It cannot be combined with `ConvertedBy`, nor used on an identifier,
   tenant, or component leaf, nor with a document type that is a provider type (`string`,
   `byte[]`, `int`, and so on: registering it by type would take over every parameter of
   that type); each is TORP0120, and so is a member already stored as an enum
   (`AsInteger`, `AsString`, `AsNativeEnum`). The message of `ConvertedBy` with `AsJsonb`
   is the same in either order. Repeated storage on one member keeps the existing
   repeated-setting diagnostic.
4. Binding reuses ADR-0021's two binder members. Core passes the database type name
   `jsonb`, the constant `Torpor.Conversion.JsonbDocuments.DatabaseType`. `JsonbDocuments`,
   the serialization calls generated code and the registry entries share, is public in
   `Torpor.Conversion`, beside the entries that call it, so `Torpor.Conversion` does not
   depend on `Torpor.Mapping`; the DSL extensions in `Torpor.Mapping.JsonbColumnMapping`
   reference only System.Text.Json. Npgsql writes the name as `DataTypeName` on an
   `NpgsqlParameter<string>`, for command and batch parameters alike, and a typed NULL for
   a null document. A plain `NpgsqlSlimDataSourceBuilder` round-trips the payload.
   Hydration reads the column with `GetString`.
5. SQL NULL maps to a nullable member's null. Non-nullable members keep the existing
   read/write refusal. Metadata never receives SQL NULL. A non-NULL JSON document
   that deserializes to null (`null` as JSON text) is refused with an
   `InvalidOperationException` that names the column; SQL NULL is the representation of
   absence. Malformed JSON propagates `JsonException`. Nested arrays use the supplied
   metadata.
6. Allow mutable documents. A JSON member's snapshot property is a `string?` holding the
   serializer's output for the document, not the document reference. `Capture` serializes
   the entity's current document (after hydration too: it never keeps the text the database
   returned). `Changes` serializes the current document and compares the two strings
   ordinal. A reverted edit is clean. Inspection never replaces the snapshot. The snapshot
   of a null document is null. Cost: one serialization and one string allocation per JSON
   member at each capture and each dirty comparison, plus one at each write. Equality means
   equality of the supplied serializer's output: not PostgreSQL's canonical JSON equality,
   and a member excluded from serialization (`[JsonIgnore]`) is not part of the document.
   Metadata and converters must produce deterministic output and must not mutate the
   document. If the serializer throws while an entity is captured or compared, the
   exception propagates from the load or the flush. Requiring immutable types was rejected
   because it would exclude the first user's ordinary mutable documents. A full refresh
   (`EntityRefresh.Full`, ADR-0023 Amendment 2) copies the row's document over the tracked
   entity and recaptures the snapshot, so the refreshed document is clean. In the generator
   the snapshot type and the snapshot expression are members of the column's conversion:
   a `JsonbConversion` variant of ADR-0021's `ColumnConversion` answers `string?` and the
   serialization call, every other conversion the field's own type and value.
7. Register JSON conversions by CLR document type and metadata instance identity.
   `MappingCatalog.AddJsonbClassConversion<T>(JsonTypeInfo<T>)` (`T : class`) and
   `AddJsonbStructConversion<T>(JsonTypeInfo<T>)` (`T : struct`, which also covers `T?`) are
   generated-code members, like `AddStructConversion`. The generated `AddTo` calls them once
   per distinct metadata expression: the `JsonbConversion` writes its own registration
   statement, as an enum storage does, not a converter entry. Registering the same metadata
   instance again makes one claim, whichever assembly registers it. There is one claim
   mechanism for enums and documents: `ValueConversion.ClaimKey` is an `object?` compared
   with `Equals`, the storage key of a generated enum (ADR-0021) and the `JsonTypeInfo<T>`
   instance of a document (reference equality). Different metadata, a component
   registration, or a hand-written conversion for the same type retains ADR-0006's deferred
   ambiguity failure; the message names each document registration by its document type and
   the type of its metadata's resolver (the `JsonSerializerContext`). DTO projections and
   native SQL holes read and bind through this registration: the entry reads with
   `GetString` and binds with the database type. Unmapped DTO document types have no
   inferred metadata and keep the existing "no conversion" failure.
8. Emit no criteria descriptor for JSON columns. Existing `Column` would expose
   ordering and other unsupported operations. Entity criteria may still filter
   other columns and hydrate documents. Native SQL can express JSON operators and
   bind documents through the registration. JSON operators and equality descriptors
   are an open question, not silently treated as text comparisons.
9. Diagnostics take TORP0120 and TORP0121, from the range reserved for this work (main
   ended at TORP0107). TORP0120 refuses conflicting
   or unsupported JSON storage (Decision 1 and 3). TORP0121 refuses an unreadable or
   mismatched metadata expression (Decision 2). Refused input must not crash the generator
   or emit broken mapping code. Existing repeated-setting and visibility diagnostics still
   apply, and the document type must be visible to generated code.

## Deviations from NHibernate

NHibernate requires a custom JSON user type. Torpor adds `AsJsonb` and requires
source-generated metadata. A serialized snapshot detects mutable document changes
without reflection or an application-written deep-copy implementation. Criteria
JSON operators are not provided in this slice.

## Consequences

No binder member is added: ADR-0021's members carry the binding. `MappingCatalog` gains two
generated-code members and `Torpor.Conversion` exports `JsonbDocuments`; both are additive.
Existing scalar, converter and enum paths stay intact. JSON snapshots allocate and no longer share the scalar path's
allocation-free dirty-check claim: a load or flush of an entity with a document costs a
serialization per document. The application owns serializer options and document contracts.
There is no schema migration or index generation. Benchmarks to run before relying on the
cost: the entity load and the dirty-check (flush of loaded, unchanged entities) benchmarks
with and without a JSON member. Avoiding a serialization of every document at every flush
(for example by comparing only when the document may have changed) is issue #97.

## Implementation slices and tests

Each behavioral test is written and observed failing before implementation. Each
slice has its own commit.

1. **Database-typed binding.** Landed with ADR-0021. New tests inspect the parameter's
   type, payload, database type and NULL on a plain slim data source with `jsonb`.
2. **JSON runtime and registrations.** Metadata-only serialization, null-document
   refusal, nullable registrations, projection and native-hole conversion, shared
   metadata deduplication and different metadata ambiguity, and the DSL signatures.
   Tests use generated System.Text.Json contexts and a fake reader.
3. **Mapping generator.** Metadata reading, binding, hydration, serialized
   snapshots, descriptor exclusion and registry emission. Tests check output and
   compilation, nullable references and structs, invalid and half-typed expressions,
   conflicting storage, and generated context members unavailable during analysis.
4. **Shared PostgreSQL scenarios and docs.** Plugin-free slim data source: round
   trip, SQL NULL, the JSON null in each kind of member, nested arrays, in-place update,
   clean/reverted dirty checks, full refresh, DTO projection and native SQL document binding. Run the shared scenarios under
   JIT in both integration and AOT test projects. Update the specification.

## Open questions

1. Add `AsJson` for PostgreSQL `json`? Recommendation: wait for a consumer; that
   type has different comparison behavior. Default: JSONB only.
2. JSON path, containment and equality criteria? Recommendation: design dedicated
   descriptors and operators with a consuming query. Default: no JSON descriptors.
3. Semantic JSON equality instead of serialized equality? Recommendation: retain
   deterministic serialized snapshots until measured workloads justify parsing or
   canonicalization. Default: ordinal serialized equality.
4. Component leaves? Recommendation: add per-leaf serialized snapshots in a later
   slice rather than retaining mutable references inside component snapshots.
   Default: refuse JSON storage on component leaves.
