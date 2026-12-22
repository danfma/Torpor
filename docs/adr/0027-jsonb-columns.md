# ADR-0027: JSONB columns through System.Text.Json source generation

- **Status:** Proposed; implemented with the recommended defaults (2026-12-11). Decision 8 amended
  by [ADR-0037](0037-jsonb-criteria-queries.md) (2026-12-21).
- **Date:** 2026-12-10, amended 2026-12-11 (ADR-0021 model) and 2026-12-21 (#97 UTF-8 snapshots)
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

The owner's 2026-12-03 requirement put querying inside documents in the first JSON version
(specification, roadmap item 4). The owner deferred it on 2026-12-11 to #106 (milestone
"Mapping breadth"), which supersedes that decision: this ADR is the storage slice only.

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
   generated code can see; a context generated code cannot see (a private or protected
   nested type, a file type) is TORP0121 with that reason. The generator emits the type
   name qualified with `global::`.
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
   `Pin?` field is `Pin`). A member no attribute names is left to the compiler. Because
   such a member does not bind, neither does a modifier written after `AsJsonb`
   (`.AsJsonb(...).Column("c")`); the generator binds it as if the `AsJsonb` call were
   absent, since `AsJsonb` returns the column mapping it is called on.
3. JSONB is explicit column storage, not an application converter. The provider value is
   a serialized `string`. Every serialization and deserialization calls an overload taking
   `JsonTypeInfo<T>`. No reflection-based overload, `EnableDynamicJson`, or driver JSON
   plugin is used. It cannot be combined with `ConvertedBy` or an enum storage
   (`AsInteger`, `AsString`, `AsNativeEnum`), nor used on an identifier, tenant, or
   component leaf; each is TORP0120. The message of `ConvertedBy` with `AsJsonb` is the
   same in either order. Nor can the document type be one the driver or Torpor already
   binds as a value, because registering it by type (Decision 7) would take over every
   parameter, scalar and projection member of that type: a provider type (`string`,
   `byte[]`, `int`, ...), `object`, an enum (ADR-0021 stores enums), or a collection of a
   provider type or of its nullable, which the driver binds as an array (an array of one,
   or a type that implements `IEnumerable<T>` of one: `string[]`, `List<int>`, `int?[]`). The generator refuses
   these (TORP0120) and the catalog's registration rejects them (`ArgumentException`).
   A collection of documents (`List<Pin>`) is a document. Repeated storage on one member
   keeps the existing repeated-setting diagnostic.
4. Binding reuses ADR-0021's two binder members. Core passes the database type name
   `jsonb`, the constant `Torpor.Conversion.JsonbDocuments.DatabaseType`. `JsonbDocuments`,
   the serialization calls generated code and the registry entries share, is public in
   `Torpor.Conversion`, beside the entries that call it, so `Torpor.Conversion` does not
   depend on `Torpor.Mapping`; the DSL extensions in `Torpor.Mapping.JsonbColumnMapping`
   reference only System.Text.Json. Npgsql writes the name as `DataTypeName` on an
   `NpgsqlParameter<string>`, for command and batch parameters alike, and a typed NULL for
   a null document. A plain `NpgsqlSlimDataSourceBuilder` round-trips the payload.
   Hydration reads the column with `GetString`.
5. SQL NULL maps to a nullable member's null. A non-nullable member refuses it at
   hydration naming the column, a struct document too (its text getter would otherwise
   fail with a bare cast error), and refuses a null at write as before. Metadata never receives SQL NULL. A non-NULL JSON document
   that deserializes to null (`null` as JSON text) is refused with an
   `InvalidOperationException` that names the column (the document type when a projection
   or a scalar reads it through the registry); SQL NULL is the representation of
   absence. Malformed JSON propagates `JsonException`. Nested arrays use the supplied
   metadata.
6. Allow mutable documents. A JSON member's snapshot property is a
   `Torpor.Conversion.JsonbSnapshot` (an `[EditorBrowsable(EditorBrowsableState.Never)]`
   `readonly struct` wrapping `byte[]?`, with `default` representing SQL NULL / absent) holding
   the serializer's UTF-8 output for the document, not the document reference. `Capture` /
   `CaptureOrNull` serializes the entity's current document into a pooled per-thread scratch writer
   (`ArrayBufferWriter<byte>` + `Utf8JsonWriter`) and copies the written span to an exact-sized
   `byte[]` (after hydration too: it never keeps the text the database returned). `Changes` emits
   `!JsonbDocuments.Matches` / `!JsonbDocuments.MatchesOrNull`, which serializes the current
   document into that same per-thread writer (respecting `typeInfo.Options`'s writer settings) and
   compares `scratch.Buffer.WrittenSpan.SequenceEqual(snapshot.Utf8)` with zero heap allocations
   for documents that fit in the retained buffer. A reverted edit is clean. Inspection never
   replaces the snapshot. The snapshot of a null document is `default`. `JsonbSnapshot` implements
   `IEquatable<JsonbSnapshot>`, `==`, `!=`, and `GetHashCode` with byte-for-byte UTF-8 equality
   (`default == default` is `true`, `new JsonbSnapshot([]) != default`). Re-entrancy is safe: taking
   the `[ThreadStatic]` scratch clears the slot into a local, so a nested `JsonConverter` allocates
   a fresh writer without corrupting the outer buffer, and returning disposes (without retaining)
   buffers larger than 64 KiB (`64 * 1024` bytes) so oversized documents are never pinned per
   thread.
   Cost: on a clean flush or `IsDirty()`, zero heap allocations per document (one UTF-8
   serialization into the thread buffer) when the document fits in 64 KiB and `JsonWriterOptions`
   stays unchanged; alternating `JsonWriterOptions` reallocates `Utf8JsonWriter`, documents larger
   than 64 KiB reallocate each call, and `SkipValidation` stays `false` in `Capture`/`Matches`.
   On capture, one exact-sized `byte[]` (smaller than the earlier UTF-16 `string` for ASCII/typical
   JSON); on a dirty write, one serialization per check, bind, and recapture. `JsonbDocuments` stays
   pure rather than caching serialized bytes between `Changes`, `BindUpdate`, and `Capture`:
   `Session.ProfileOf` peeks ahead via `HasNext()`/`HasCheckedWrite()`, `WriteExecution.Fill` and
   `StatementsInTransaction.Execute` interleave `PrepareWrite`/`BindUpdate` with `writes.Next()`
   and `Changes` write by write, `Session.AcceptWrites`/`SettleLoaded` recapture only after
   execution succeeds, `IsDirty()` calls `Changes` only, and cross-phase mutable state would risk
   stale bytes or pinning if a document changed or a flush aborted. Equality means byte-for-byte
   equality of the supplied serializer's UTF-8 output: not PostgreSQL's canonical JSON equality,
   and a member excluded from serialization (`[JsonIgnore]`) is not part of the document.
   A JSON property the document type does not declare is dropped at deserialization and so
   is gone when the document is written back; a type that must keep such properties
   declares `[JsonExtensionData]`.
   Metadata and converters must produce deterministic output and must not mutate the
   document. If the serializer throws while an entity is captured or compared, the
   exception propagates from the load or the flush (`ReturnScratch` runs in `finally` to reset and
   retain the writer, or dispose it when oversized or displaced by a re-entrant call).
   Requiring immutable types was rejected because it would exclude the first user's ordinary
   mutable documents. A full refresh (`EntityRefresh.Full`, ADR-0023 Amendment 2) copies the row's
   document over the tracked entity and recaptures the snapshot, so the refreshed document is
   clean. In the generator the snapshot type, capture call, and comparison call are one strategy
   of the column's conversion: `JsonbConversion` answers `JsonbSnapshot`, `Capture` /
   `CaptureOrNull`, and `Matches` / `MatchesOrNull`; every other conversion answers none (the
   field's own type, value, and `EqualityComparer<T>.Default`). It applies to a scalar member's
   single column; a component or a reference keeps its own value.
7. Register JSON conversions by CLR document type and metadata instance identity.
   `MappingCatalog.AddJsonbClassConversion<T>(JsonTypeInfo<T>)` (`T : class`) and
   `AddJsonbStructConversion<T>(JsonTypeInfo<T>)` (`T : struct`, which also covers `T?`) are
   generated-code members, like `AddStructConversion`. The generated `AddTo` calls them once
   per distinct metadata expression. Every conversion answers the registration statements
   it writes for itself through one member: an enum storage its storage and its column's
   DDL, a `JsonbConversion` its metadata, a named converter none (it is a converter entry). Registering the same metadata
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
8. *(Amended by [ADR-0037](0037-jsonb-criteria-queries.md), 2026-12-21.)* Originally emitted no
   criteria descriptor for JSON columns because existing `Column` would expose ordering and other
   unsupported operations. ADR-0037 replaces this exclusion with generated nested typed `jsonb`
   path, containment, existence, and ordering descriptors on `<Entity>Columns`, while keeping
   signature queries limited to flat comparable columns (`TORP0082`).
9. Diagnostics are TORP0120 and TORP0121. The coordinator originally reserved TORP0120–TORP0129 for
   this work so that branches developed in parallel do not collide (composite keys use
   TORP0110–TORP0119; main ended at TORP0107); this work uses only TORP0120 and TORP0121 and
   releases TORP0122–TORP0129 (with TORP0122 and TORP0123 taken by [ADR-0030](0030-converted-versions.md)). TORP0120 refuses conflicting
   or unsupported JSON storage (Decision 1 and 3). TORP0121 refuses an unreadable or
   mismatched metadata expression (Decision 2). Refused input must not crash the generator
   or emit broken mapping code. Existing repeated-setting and visibility diagnostics still
   apply, and the document type must be visible to generated code.

## Deviations from NHibernate

NHibernate requires a custom JSON user type. Torpor adds `AsJsonb` and requires
source-generated metadata. A serialized snapshot detects mutable document changes
without reflection or an application-written deep-copy implementation. Criteria
JSON operators are not provided in this slice: the owner deferred querying inside
documents to #106.

## Consequences

No binder member is added: ADR-0021's members carry the binding. `MappingCatalog` gains two
generated-code members, `Torpor.Conversion` exports `JsonbDocuments` and `JsonbSnapshot`
(the latter hidden with `EditorBrowsableState.Never`), and `Torpor.Mapping` exports
`JsonbColumnMapping` (the two `AsJsonb` extensions); all are additive. `JsonbDocuments.Serialize`
and both `SerializeOrNull` overloads remain exported for binary compatibility (generated snapshots
no longer call `SerializeOrNull`). Existing scalar,
converter and enum paths stay intact. Querying inside documents is not part of this ADR (#106).
Snapshot capture allocates one exact-sized UTF-8 `byte[]` per document, and clean dirty checks
allocate zero bytes per document (issue #97, amended 2026-12-21; measured in
[benchmark 0020](../benchmarks/0020-jsonb-clean-flush.md), though pure dirty check without
`jsonb` is not measured separately) while still serializing into the pooled per-thread writer.
The application owns serializer options and document contracts. There is no schema migration or
index generation.

## Implementation slices and tests

Each behavioral test is written and observed failing before implementation.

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
   clean/reverted dirty checks, full refresh, DTO projection and native SQL document
   binding. The shared scenarios run under JIT in the integration tests and as a Native
   AOT executable in the AOT tests. Update the specification.

## Open questions

1. Add `AsJson` for PostgreSQL `json`? Recommendation: wait for a consumer; that
   type has different comparison behavior. Default: JSONB only.
2. Semantic JSON equality instead of serialized equality? Recommendation: retain
   deterministic serialized snapshots until measured workloads justify parsing or
   canonicalization. Default: byte-for-byte UTF-8 serialized equality.
3. Component leaves? Recommendation: add per-leaf serialized snapshots in a later
   slice rather than retaining mutable references inside component snapshots.
   Default: refuse JSON storage on component leaves.

## Decided

- JSON path, containment and equality criteria: deferred by the owner on 2026-12-11 to
  #106 (Decision 8). Until then there are no JSON descriptors, and native SQL binds
  documents through the registry.
