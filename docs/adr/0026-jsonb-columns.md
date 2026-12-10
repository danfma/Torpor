# ADR-0026: JSONB columns through System.Text.Json source generation

- **Status:** Proposed. The recommended defaults are implementable.
- **Date:** 2026-12-10
- **Amends:** ADR-0002 (column storage), ADR-0006 Decision 5 (registered conversions),
  ADR-0021 Decision 2 (database-typed binding), and ADR-0025 (dirty checking).

## Context

The first user stores documents as PostgreSQL `jsonb`. Today it writes text with a
`::jsonb` cast and reads with `::text`. Torpor must do this without reflection-based
serialization. The application supplies System.Text.Json source-generated metadata.

The survey at `41ee2d2` found `ColumnMapping.ConvertedBy`, `MappingReader`,
`ColumnBinding`, `ColumnReadExpression`, `PersistenceEmitter`, `MappingCatalog`,
and `ValueConversions`. Entity snapshots currently retain CLR values. That would
miss an in-place edit of a document retained by reference. DTO readers use the
factory's conversion registry, not the entity's column reader.

ADR-0021 specifies `AddWithDatabaseType` and `AddNullWithDatabaseType`. Those
members are not implemented on this base. This ADR implements that same contract;
it does not add a second JSON-specific binder port.

## Decisions

1. Add `ColumnMapping<T>.AsJsonb(JsonTypeInfo<T> typeInfo)`. The existing DSL spells
   the recommended mapping as
   `Property(x => x.Settings).Column("settings").AsJsonb(AppJsonContext.Default.Settings)`.
   `Field<T>("_settings")` works too. There is no `Map` method in this version.
   Nullable fields may supply metadata for the non-nullable document type through
   a lifted extension. Metadata must be an accessible static member, or the
   generated `Context.Default.Member` of a `JsonSerializerContext`. The generator
   qualifies its type name. It never executes the mapping or the metadata.
   Source generators cannot see each other's output. The context form is therefore
   recognized from its declared context and `JsonSerializableAttribute`; the C#
   compiler checks the final generated member. Arbitrary calls and instance or
   local expressions are refused. `AsJson` is deferred.
2. JSONB is explicit column storage, not an application converter. It cannot be
   combined with `ConvertedBy`, repeated storage, identifiers, versions, tenants,
   or component leaves in this slice. The provider value is a serialized `string`.
   Every serialization and deserialization calls an overload taking `JsonTypeInfo<T>`.
   No reflection-based overload, `EnableDynamicJson`, or driver JSON plugin is used.
3. Reuse ADR-0021's required binder members. Core carries the database type name
   `jsonb`. Npgsql sets `NpgsqlDbType.Jsonb` for that built-in name and uses
   `DataTypeName` for other names, including native enums. Both command and batch
   parameters receive the same type. NULL receives the same database type.
   A plain `NpgsqlSlimDataSourceBuilder` must round-trip the string payload.
4. SQL NULL maps to a nullable member's null. Non-nullable members keep the existing
   read/write refusal. Metadata never receives SQL NULL. A non-NULL JSON document
   that deserializes to null is refused; SQL NULL is the representation of absence.
   Malformed JSON propagates `JsonException`. Nested arrays use the supplied metadata.
5. Allow mutable documents. A JSON member's snapshot is its serialized string,
   not the document reference. `Capture` serializes once; `Changes` serializes the
   current document and compares ordinal string values. A reverted edit is clean.
   Inspection never replaces the snapshot. This costs O(document size) work and a
   string allocation per capture and dirty comparison. Writes serialize again.
   Equality means equality of the supplied serializer's output, not PostgreSQL's
   canonical JSON equality. Metadata and converters must produce deterministic
   output and must not mutate the document. Requiring immutable types was rejected
   because it would exclude the first user's ordinary mutable documents.
6. Register JSON conversions by CLR document type, metadata instance identity and
   database storage. Reusing the same metadata instance makes one claim. Different
   metadata, a component registration, or a hand-written conversion for the same
   type retains ADR-0006's deferred ambiguity failure. DTO projections and native
   SQL holes read and bind through this registration. Nullable structs get a lifted
   registration. Unmapped DTO document types have no inferred metadata.
7. Emit no criteria descriptor for JSON columns. Existing `Column` would expose
   ordering and other unsupported operations. Entity criteria may still filter
   other columns and hydrate documents. Native SQL can express JSON operators and
   bind documents through the registration. JSON operators and equality descriptors
   are an open question, not silently treated as text comparisons.
8. Diagnostics follow the highest current id, TORP0101. TORP0102 refuses conflicting
   or unsupported JSON storage. TORP0103 refuses an unreadable or mismatched metadata
   expression. Refused input must not crash the generator or emit broken mapping
   code. Existing repeated-setting and visibility diagnostics still apply.

## Deviations from NHibernate

NHibernate requires a custom JSON user type. Torpor adds `AsJsonb` and requires
source-generated metadata. A serialized snapshot detects mutable document changes
without reflection or an application-written deep-copy implementation. Criteria
JSON operators are not provided in this slice.

## Consequences

`IParameterBinder` gains ADR-0021's two required members. This is a public breaking
change for binder implementers. Existing scalar and converter paths stay intact.
JSON snapshots allocate and no longer share the scalar path's allocation-free
dirty-check claim. The application owns serializer options and document contracts.
There is no schema migration or index generation.

## Implementation slices and tests

Each behavioral test is written and observed failing before implementation. Each
slice has its own commit.

1. **Database-typed binding.** Required binder members and sink forwarding; Npgsql
   typed strings and typed NULL; update test binders and reject typed key collection.
   Tests inspect parameter type, payload, database type and NULL.
2. **JSON runtime and registrations.** Metadata-only serialization, null-document
   refusal, nullable registrations, projection and native-hole conversion, shared
   metadata deduplication and different metadata ambiguity. Tests use generated
   System.Text.Json contexts and a fake reader or real driver as appropriate.
3. **Mapping generator.** DSL, metadata reading, binding, hydration, serialized
   snapshots, descriptor exclusion and registry emission. Tests check output and
   compilation, nullable references and structs, invalid and half-typed expressions,
   conflicting storage, and generated context members unavailable during analysis.
4. **Shared PostgreSQL scenarios and docs.** Plugin-free slim data source: round
   trip, SQL NULL, nested arrays, in-place update, clean/reverted dirty checks,
   DTO projection and native SQL document binding. Run the shared scenarios under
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
