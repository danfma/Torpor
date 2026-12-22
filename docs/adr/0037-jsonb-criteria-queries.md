# ADR-0037: Querying inside `jsonb` documents through generated criteria

- **Status:** Accepted and built (2026-12-21; owner approved recommended defaults)
- **Date:** 2026-12-21
- **Issue:** #106 (Milestone `Mapping breadth`)
- **Diagnostics:** TORP0210 to TORP0229 (reserved; TORP0210 to TORP0219 assigned below,
  TORP0220 to TORP0229 held for follow-up JSON slices)
- **Builds on:** [ADR-0002](0002-mapping-dsl.md) (mapping DSL),
  [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (dialect/binding contract and
  `IColumnArrayUpdateDialect` capability-interface precedent, `#142`),
  [ADR-0006](0006-query-runtime-contract.md) (neutral SQL AST, `ISqlDialect`, registered
  conversions), [ADR-0011](0011-criteria-queries.md) (generated column descriptors,
  `ICriteria<T>`, `Restrictions`, immutable criteria definitions),
  [ADR-0013](0013-multi-tenancy.md) (mandatory render-time tenant predicate),
  [ADR-0015](0015-dto-projection-runtime-shape.md) (DTO projections and registry conversions),
  [ADR-0021](0021-enum-mappings.md) (database-typed binding and enum storage),
  [ADR-0023](0023-session-context-and-repositories.md) (`SessionContext`, repositories,
  `CriteriaColumns`, `TORP0082`), [ADR-0027](0027-jsonb-columns.md) (`AsJsonb`,
  `JsonbDocuments`, UTF-8 snapshots), and [ADR-0033](0033-stateless-session.md)
  (`IStatelessSession.Query<T>()` and `StatelessCriteria<TEntity>`).
- **Amends:** ADR-0027 Decision 8 (replaces empty criteria exclusion with
  typed JSONB path, containment, existence, and ordering descriptors); ADR-0011 Decisions 1, 2,
  and 5 (adds JSON descriptor types and JSON `SqlOrder` nodes); ADR-0023 (keeps
  `ContextColumn.IsComparable` false for `jsonb` columns and gives `TORP0082` a
  conversion-supplied refusal reason for non-comparable columns); ADR-0006 Decision 1 (opt-in
  `IJsonSqlDialect` follows `IColumnArrayUpdateDialect` so non-JSON dialects throw
  `NotSupportedException` instead of failing to compile).

## Context

[ADR-0027](0027-jsonb-columns.md) shipped PostgreSQL `jsonb` storage through
`System.Text.Json` source-generated `JsonTypeInfo<T>` metadata, with zero reflection and a
plain `NpgsqlSlimDataSourceBuilder` (no `EnableDynamicJson`, no plugin). It deliberately
deferred querying inside documents to #106.

On `main` (`72d3fbb`), the current seams are:

- **Metadata reading (`JsonbStorageReader.cs`).**
  `src/Torpor.Generators/Mapping/Documents/JsonbStorageReader.cs` (L11–L21) reads the metadata
  argument of `AsJsonb` from syntax because source generators do not see each other's output.
  `ContextMemberOf` (L213) accepts `Context.Default.Member` for a visible
  `JsonSerializerContext`; `HiddenContextOf` (L250) identifies inaccessible contexts so
  `MetadataOf` (L195–L201) and `Unreadable` (L424–L438) report `TORP0121`; `StaticMemberOf`
  (L267) accepts any accessible static field or property typed `JsonTypeInfo<T>`.
  `AttributedTypeOf` (L339) and `SerializableTypeOf` (L365) inspect `[JsonSerializable]`
  attributes only to check `TypeInfoPropertyName` / default names against the document type.
  Nothing reads `[JsonSourceGenerationOptions]`, `[JsonPropertyName]`, `[JsonIgnore]`, nested
  member schemas, or converters.
- **Conversion model (`JsonbConversion.cs`).**
  `src/Torpor.Generators/Mapping/Documents/JsonbConversion.cs` (L14–L15) stores
  `(Metadata, Document, IsStruct)`, sets `DatabaseTypeExpression` to
  `JsonbDocuments.DatabaseType` (L35), binds through
  `sink.AddWithDatabaseType(..., JsonbDocuments.DatabaseType)` (L50–L54), and explicitly
  disables criteria via `public override bool AllowsCriteria => false;` (L24).
- **Runtime serialization (`JsonbDocuments.cs`).**
  `src/Torpor/Conversion/JsonbDocuments.cs` exposes `public const string DatabaseType = "jsonb"`
  (L23) and `Serialize<T>(T document, JsonTypeInfo<T> typeInfo)` (L35), plus `SerializeOrNull`
  (L46, L54) and UTF-8 snapshot helpers (`Capture` / `Matches`).
- **Criteria model and emission.**
  `ColumnConversion.AllowsCriteria` (`src/Torpor.Generators/Mapping/EntityMap.cs`, L737)
  defaults to `true`, forwarded by `MappedColumn.AllowsCriteria` (L674).
  `CriteriaColumn.Descriptor` (`src/Torpor.Generators/Mapping/CriteriaColumn.cs`, L18–L21)
  returns `null` when `Member.IsGeneratedVersion || !Column.AllowsCriteria`.
  `CriteriaDescriptor` (`src/Torpor.Generators/Mapping/CriteriaDescriptor.cs`, L4–L8) has only
  `Column` and `TextColumn`. `ColumnsEmitter`
  (`src/Torpor.Generators/Mapping/Emission/ColumnsEmitter.cs`, L7–L132) skips `null`
  descriptors and is invoked from `MappingPipeline.cs` (L242). `GeneratedNameConflicts`
  (`src/Torpor.Generators/Mapping/GeneratedNameConflicts.cs`, L16–L63) and `ContextEntity.Of`
  (`src/Torpor.Generators/Contexts/ContextEntity.cs`, L68–L76) both consume
  `EntityMap.CriteriaColumns` (`EntityMap.cs`, L87–L88).
  `ContextEntity.Of` (L71) previously computed `IsComparable` as `column.Descriptor is not null`,
  and `SignatureQueryBinder` (`SignatureQueryBinder.cs`) hardcoded the ADR-0016 version message
  for `TORP0082`. Both now read `ColumnConversion.CriteriaDescriptor` and
  `ColumnConversion.NonComparabilityReason` through `CriteriaColumn`, keeping `IsComparable` false
  for `JsonColumn` and naming `jsonb` documents in `TORP0082`. `ColumnsShapeTests`
  (`tests/Torpor.Generators.Tests/Contexts/ColumnsShapeTests.cs`) verifies the split between
  flat comparable descriptors and JSON descriptors.
  `SqlTemplateBinder` (`src/Torpor.Generators/Contexts/Queries/Sql/SqlTemplateBinder.cs`,
  L225–L246) resolves `{Entity.Member}` against `entity.Columns` by `Path`/`Name` without
  checking `IsComparable`, so `{Entity.Payload}` works in native `[Sql]` templates.
- **Visibility and blocking tags.**
  `EntityMap.CriteriaIsPublic` (`EntityMap.cs`, L70–L74) and `MappingReader.Jsonb`
  (`src/Torpor.Generators/Mapping/Reading/MappingReader.cs`, L2555–L2607) check both the root
  document type (`PublicType(document)`) and `JsonbConversion.AllExposedTypesArePublic`
  (forwarded from `JsonbSchema.AllExposedTypesArePublic`). `MappingReader` tracks blocking
  diagnostics via `diagnostic.IsBlocking`, which checks
  `!Descriptor.CustomTags.Contains(PipelineDiagnostic.NonBlockingTag)`
  (`src/Torpor.Generators/Pipeline/PipelineDiagnostic.cs`, L14, L37–L38) — **not**
  `DiagnosticSeverity`. `TORP0136` (`MappingDiagnostics.cs`) is the repo precedent for
  non-blocking diagnostics (`customTags: [PipelineDiagnostic.NonBlockingTag]`).
- **Criteria runtime.**
  `Column<TEntity, TValue>` (`src/Torpor/Sessions/Queries/Criteria/Column.cs`, L13–L116)
  exposes `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `In`, `IsNull`, `IsNotNull`, `Asc`, and `Desc`.
  `TextColumn<TEntity, TValue>` (`TextColumn.cs`, L12–L46) adds `Like(string)`.
  `Restrictions` (`Restrictions.cs`, L9–L26) provides `And`, `Or`, and `Not`.
  `Criterion<TEntity>` (`Criterion.cs`, L10–L26) has an internal constructor and owns
  `Validate`, `Syntax(ref int parameter)`, and `Bind(ParameterSink)`.
  `Order<TEntity>` (`Order.cs`, L9–L29) currently holds only `(EntityShape, int, bool)` and
  constructs `AscendingOrder` / `DescendingOrder` over a bare `ColumnReference`.
  `CriteriaDefinition<TEntity>` (`CriteriaDefinition.cs`, L10–L146) is shared by both
  `SessionCriteria<TEntity>` (`SessionCriteria.cs`, L17–L144) and `StatelessCriteria<TEntity>`
  (`src/Torpor/Sessions/Stateless/StatelessCriteria.cs`, L20–L173).
  `SelectShape<TEntity>` (`SelectShape.cs`, L11–L55) emits `SelectStatement.From(...)` with
  `SqlOrder[]`. `CriteriaRenderContext` (`CriteriaRenderContext.cs`, L9–L45) appends the
  mandatory tenant equality predicate and keys `CriteriaCommandShape`'s single-slot cache
  (`CriteriaCommandShape.cs`, L8–L36).
- **Binding and placeholders.**
  `IParameterBinder` (`src/Torpor/Sql/Binding/IParameterBinder.cs`) already exposes
  `AddArray<T>` (L53), `AddWithDatabaseType` (L71), and `AddNullWithDatabaseType` (L78).
  `ParameterSink` (`src/Torpor/Sql/Binding/ParameterSink.cs`, L33–L53) wraps `Add` (L33),
  `AddNull` (L38), `AddWithDatabaseType` (L47), and `AddNullWithDatabaseType` (L52) — it does
  **not** wrap `AddArray<T>`.
  `NpgsqlParameterBinder` (`src/Torpor.Npgsql/Binding/NpgsqlParameterBinder.cs`) uses
  `PlaceholderStyle.Positional` (`$1`, L31). Its `AddWithDatabaseType` (L148–L158) binds
  `NpgsqlParameter<string>` with `DataTypeName = "jsonb"` on a plain slim data source, whereas
  `AddArray<T>` (L112; remarks L100–L102) **requires `NpgsqlSlimDataSourceBuilder.EnableArrays()`**.
  `PlaceholderStyle` (`src/Torpor/Sql/PlaceholderStyle.cs`, L7–L14) defines only `Positional`
  (`$1`) and `Named` (`@p0`); `PlaceholderWriter` (`src/Torpor/Sql/PlaceholderWriter.cs`,
  L9–L95) and `SqlTextWriter` (`src/Torpor/Sql/Syntax/SqlTextWriter.cs`, L15–L94) never parse
  or rewrite `?`.
- **SQL AST and dialect contract.**
  `SqlExpression` (`src/Torpor/Sql/Syntax/SqlExpression.cs`, L8–L19) and `SqlOrder`
  (`SqlOrder.cs`, L4–L10) are closed bases with internal constructors.
  `AscendingOrder` (`AscendingOrder.cs`, L6–L26) and `DescendingOrder`
  (`DescendingOrder.cs`, L6–L26) accept only `ColumnReference`.
  `ISqlDialect` (`src/Torpor/Sql/Syntax/ISqlDialect.cs`, L31–L260) requires one abstract
  `Write` per concrete node with no default implementations.
  `IColumnArrayUpdateDialect` (`src/Torpor/Sql/Syntax/IColumnArrayUpdateDialect.cs`, L20–L29)
  established the optional capability-interface precedent for PostgreSQL-specific syntax
  (`ColumnArrayUpdateStatement.Accept`, L89–L101, throws `NotSupportedException` when absent).
  `PostgreSqlDialect` (`src/Torpor/Sql/Dialects/PostgreSqlDialect.cs`, L13) implements both
  `ISqlDialect` and `IColumnArrayUpdateDialect`, and `WriteOperand` (L555–L567) already
  parenthesizes every operand other than `ColumnReference` and `ParameterReference`. Note that
  `PostgreSqlDialect.WriteDatabaseType` (L755–L764) calls `writer.WriteIdentifier`, so it
  quotes type names (`::"integer"`) and must **not** be used for built-in cast keywords.
  `PublicSyntaxContractTests` (`tests/Torpor.Tests/Sql/Syntax/PublicSyntaxContractTests.cs`,
  L161–L254) pins the public type/member surface and checks that every method on
  `dialectInterfaces = [typeof(ISqlDialect), typeof(IColumnArrayUpdateDialect)]` (L215) is
  abstract and maps 1:1 to a concrete node.
  Existing test dialects `QuotingDialect` (`tests/Torpor.Tests/Sql/Syntax/QuotingDialect.cs`)
  and `BracketDialect` (`tests/Torpor.Samples.Tests/Dialects/BracketDialect.cs`) implement only
  `ISqlDialect`, while `DelegatingDialect` (`tests/Torpor.Tests/Sql/Syntax/DelegatingDialect.cs`)
  implements both `ISqlDialect` and `IJsonSqlDialect`.
- **Generator packaging and diagnostic space.**
  `Torpor.Generators` targets `netstandard2.0` (`src/Torpor.Generators/Torpor.Generators.csproj`,
  L8) with no `System.Text.Json` package reference, so it reads `System.Text.Json` attributes
  by symbol namespace and name just like `JsonbStorageReader`.
  `TORP0210`–`TORP0219` are registered in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md`
  and documented in `docs/guide/diagnostics-reference.md` (with `TORP0220`–`TORP0229` reserved
  for follow-up JSON slices).
- **NHibernate familiarity note.**
  NHibernate has no built-in strongly typed JSONB path criteria API; consumers fall back to
  custom `IUserType` implementations, dialect SQL functions, or `Restrictions.SqlRestriction`.
  EF Core + Npgsql translates LINQ over `ToJson()` owned types into `->`/`->>`/`#>>` and
  offers `EF.Functions.JsonContains`, `JsonExists`, `JsonExistsAny`, and `JsonExistsAll`.
  Torpor preserves NHibernate-style criteria composition (`Query<T>()`, `Where`, `OrderBy`,
  `Restrictions`, `Eq`/`Ne`/`Lt`/`Le`/`Gt`/`Ge`/`In`/`Like`/`IsNull`/`IsNotNull`/`Asc`/`Desc`)
  while adopting PostgreSQL-native `Contains`, `HasKey`, `HasAnyKey`, and `HasAllKeys`
  semantics with zero reflection and zero runtime expression trees.

## Decision 1: Compile-time JSON path extraction from `JsonSerializerContext`

Because Roslyn source generators cannot observe another generator's output, Torpor derives the
wire JSON schema of each `AsJsonb` column directly from Roslyn symbols on the
`JsonSerializerContext` and the document CLR graph — **never** by running serializers or
inspecting runtime `JsonTypeInfo<T>` instances.

### Context options and naming policies

When the metadata expression is `Context.Default.Member` (`JsonbStorageReader.ContextMemberOf`,
L213), the generator reads `[JsonSourceGenerationOptions(...)]` on the declared `context`
class symbol (by namespace `System.Text.Json.Serialization` and attribute name):

- **`JsonSerializerDefaults` constructor argument:** read before named arguments.
  `JsonSerializerDefaults.General` (`0`) and .NET 11's `JsonSerializerDefaults.Strict` (`2`)
  default `PropertyNamingPolicy` to `Unspecified`; `JsonSerializerDefaults.Web` (`1`) defaults
  `PropertyNamingPolicy` to `CamelCase`. An explicit `PropertyNamingPolicy` named argument
  overrides the constructor default. Any other integer value or unreadable constant reports
  `TORP0213`.
- **`PropertyNamingPolicy`:** supports the six `JsonKnownNamingPolicy` constants (`0..5`):
  `Unspecified` (0), `CamelCase` (1), `SnakeCaseLower` (2), `SnakeCaseUpper` (3),
  `KebabCaseLower` (4), and `KebabCaseUpper` (5). The generator implements exact matching
  string transforms in `netstandard2.0` (`JsonNamingPolicyTransform`, verified by generator tests
  against `System.Text.Json.JsonNamingPolicy.*`). Any value outside `0..5` (including .NET 11's
  `PascalCase = 6`) reports `TORP0213`.
- **`DictionaryKeyPolicy`:** validates the same `0..5` `JsonKnownNamingPolicy` range (`TORP0213`
  outside `0..5`). Because dictionary keys are supplied at runtime to `Entry(string key)` /
  `HasKey(string key)`, `Entry(key)` and `HasKey(key)` take the **raw wire key** as written (no
  hidden allocation or runtime policy transform; see Open Question 4).
- **`DefaultIgnoreCondition`:** validated against `JsonIgnoreCondition` (`0..5`; out-of-range
  values report `TORP0213`). `Never`, `WhenWritingNull`, `WhenWritingDefault`, and `WhenReading`
  keep descriptors (`Always` and `WhenWriting` on members omit them). When `WhenWritingDefault`
  applies to a **non-nullable value type** (either globally via `DefaultIgnoreCondition` or
  per-member via `[JsonIgnore(Condition = WhenWritingDefault)]`), the generator emits
  non-blocking `TORP0219` (`Info`, `NonBlockingTag`) noting that default values (such as `0` or
  `false`) are omitted from JSON rather than stored: `Attempts.Eq(0)` misses omitted rows,
  `IsNull()` matches them, and `HasKey("attempts")` returns `false`.
- **`IgnoreReadOnlyProperties` and `IgnoreReadOnlyFields`:** when `IgnoreReadOnlyProperties` is
  `true`, properties without an accessible setter (`SetMethod is null`, or a non-public setter
  without `[JsonInclude]`) are omitted (keeping `{ get; set; }` and `{ get; init; }`). When
  `IgnoreReadOnlyFields` is `true`, `readonly` fields are omitted.
- **`UseStringEnumConverter`:** when `true`, enums without a conflicting per-property or
  per-type `[JsonConverter]` are treated as string-serialized enums (member names, honoring
  constant `[JsonStringEnumMemberName("...")]` attributes on .NET 9+).
- **`PropertyNameCaseInsensitive`:** ignored for output naming; PostgreSQL `jsonb` keys are
  always case-sensitive.
- **`NumberHandling`:** ignored by static schema extraction; `WriteAsString` does not block
  typed comparisons (PostgreSQL casts `"42"::integer` cleanly, and `@>` probes serialize through
  `JsonTypeInfo<T>`).
- **`ReferenceHandler`:** if `ReferenceHandler.Preserve` is set on
  `[JsonSourceGenerationOptions]`, `System.Text.Json` wraps objects and arrays in `$id`/`$ref`/
  `$values` metadata envelopes whose shapes cannot be queried via flat paths. The generator
  emits no nested path descriptors and reports non-blocking `TORP0210`.
- **`Converters` array on `[JsonSourceGenerationOptions]`:** each element is checked
  individually. Recognized `JsonStringEnumConverter` / `JsonStringEnumConverter<TEnum>`
  entries with no custom naming-policy argument are handled by the enum rule below. A custom
  subclass of `JsonStringEnumConverter` stops root inference and reports non-blocking
  `TORP0216`. Any other custom `JsonConverter<T>` prevents static inference for matching types
  (`TORP0210`), and a `JsonConverterFactory` stops root inference (`TORP0210`).
- **Non-context static `JsonTypeInfo<T>` (`StaticMemberOf`, L267):** the generator cannot see
  `JsonSerializerOptions` built in a static initializer at runtime. Because a runtime converter
  or policy could serialize an object as a JSON array or scalar, only root `Contains`,
  `ContainsJson`, `IsNull`, and `IsNotNull` are emitted, alongside non-blocking `TORP0211`.
- **Same CLR document type with two contexts:** because descriptors live on `<Entity>Columns`
  scoped to that column's `JsonbConversion.Metadata`, two entities mapping the same document
  type with `CamelCase` and `SnakeCaseLower` contexts each get their own exact wire names with
  zero collision or ambiguity.

### Member scanning, converters, collections, and safety

For each object/record/struct type reachable from the document root, the generator scans
members matching `System.Text.Json` serialization rules:

- **Included members:** public readable instance properties, public instance fields when
  `IncludeFields = true` on `[JsonSourceGenerationOptions]` or when annotated `[JsonInclude]`,
  and properties with a non-public accessor (`private get`/`private set`/`init`) annotated
  `[JsonInclude]`. Note: `System.Text.Json` does **not** serialize arbitrary `private` fields
  or wholly `private` properties even with `[JsonInclude]`, so Torpor skips them rather than
  pretending they exist on the wire.
- **Excluded members:** indexers (`property.IsIndexer`), explicit interface implementations
  (`ExplicitInterfaceImplementations.Length > 0`), write-only properties
  (`GetMethod is null || (GetMethod.DeclaredAccessibility != Public && !hasJsonInclude)`), and
  `static` members.
- **Inheritance, `override`, and `new`:** walk base classes (stopping at `object`/value types)
  for inherited serializable members. Deduplicate `override` chains to the most-derived
  declaration while walking `OverriddenProperty` from derived to base so inherited
  `[JsonPropertyName]`, `[JsonIgnore]`, `[JsonInclude]`, `[JsonExtensionData]`, and
  `[JsonConverter]` attributes are preserved. If a `new`-shadowing member and its hidden base
  member both serialize under the same wire name, emit `TORP0215` naming both declaring types
  (mirroring `System.Text.Json`'s runtime collision error).

For each surviving member:

1. **`[JsonPropertyName("wire")]`:** overrides `PropertyNamingPolicy` with the exact literal
   string constant (non-constant or `\0`-containing names report `TORP0213`).
2. **`[JsonIgnore]`:** omits the member when `Condition` is omitted or
   `JsonIgnoreCondition.Always`. `WhenWritingNull` keeps the descriptor; `WhenWritingDefault`
   keeps it and emits `TORP0219` on non-nullable value types.
3. **Nested objects and structs (including `Nullable<T>`):** recurse into a nested descriptor
   type carrying the extended path prefix. Nullable reference and nullable struct properties
   still expose child descriptors (missing parent or JSON `null` parent evaluates to SQL
   `NULL` in PostgreSQL).
4. **Integer and enum types:**
   - **Narrow/unsigned CLR integers** widen safely to avoid `Npgsql`'s `uint` -> `xid` mapping:
     `byte`/`sbyte`/`short` -> `JsonScalarType.Int16` (`::smallint`, bind via `sink.Add<short>`);
     `ushort`/`int` -> `JsonScalarType.Int32` (`::integer`, bind via `sink.Add<int>`);
     `uint`/`long` -> `JsonScalarType.Int64` (`::bigint`, bind via `sink.Add<long>`).
     **`ulong` is refused** (`TORP0218`) because no PostgreSQL integer type holds its full
     range.
   - **Numeric enums** (default) follow `EnumStorageReader.ProviderOf`
     (`src/Torpor.Generators/Mapping/Enums/EnumStorageReader.cs`, L450–L459):
     `byte`/`sbyte`/`short` -> `Int16`, `ushort`/`int` -> `Int32`, `uint`/`long` -> `Int64`,
     and **all `ulong` enums are refused** (`TORP0218`).
   - **String-backed enums** (`UseStringEnumConverter = true` or
     `[JsonConverter(typeof(JsonStringEnumConverter))]` /
     `[JsonConverter(typeof(JsonStringEnumConverter<TEnum>))]` matching the inspected enum type):
     honor constant `[JsonStringEnumMemberName("...")]` (.NET 9+); non-constant attribute
     arguments report `TORP0213`. Duplicate serialized enum member names (mirroring `TORP0065`)
     report `TORP0215`. `[Flags]` enums, empty enums, enums with duplicate underlying values,
     mismatched `JsonStringEnumConverter<TOther>`, and custom `JsonStringEnumConverter`
     subclasses emit non-blocking `TORP0216` with no typed scalar descriptor.
   - String-backed enums emit `JsonStringEnumPath<TEntity, TEnum>` (`where TEnum : struct, Enum`;
     Decision 2), exposing `Eq`, `Ne`, `In`, `Like(string rawPattern)`, `IsNull`, and
     `IsNotNull` — intentionally **no** `Lt`/`Le`/`Gt`/`Ge` or `Asc`/`Desc` because
     lexicographic wire order does not match CLR enum declaration order. Undefined enum values
     (e.g., `(Status)999`) throw `ArgumentOutOfRangeException` before binding.
5. **Custom `[JsonConverter(typeof(...))]` and `JsonConverterAttribute` subclasses:** if a custom
   converter (other than the recognized `JsonStringEnumConverter` forms above) or any custom
   subclass of `JsonConverterAttribute` applies to a member or type, its wire shape cannot be
   inferred statically. The generator stops inference on that node (opaque `JsonColumn` at root;
   member omitted when nested, while parent `HasKey`/`IsNull`/`IsNotNull` still work) and reports
   non-blocking `TORP0210` (`Info` with `PipelineDiagnostic.NonBlockingTag`, matching `TORP0136`,
   so existing ADR-0027 mappings keep compiling under `TreatWarningsAsErrors`). Unreadable
   `[JsonConverter(...)]` constructor arguments report `TORP0213`.
6. **Unsupported leaf and non-object types:** `TimeSpan` (STJ `"c"` format `"2.03:04:05"` fails
   PostgreSQL `::interval` with `22007`), `ulong`, `ulong` enum, `char`, `Uri`, `System.Version`,
   `JsonElement`, `JsonDocument`, `JsonNode`, `JsonObject`, `JsonArray`, `JsonValue`, `byte[]`,
   `Half`, `Int128`, `UInt128`, `object`, interfaces, delegates, type parameters, `ref struct`s,
   and root or nested non-`string`-key dictionaries emit no typed comparison descriptor (opaque
   `JsonColumn` at root; omitted when nested) and report non-blocking `TORP0218`.
7. **Arrays and collections (`T[]`, `List<T>`, `IReadOnlyList<T>`, `HashSet<T>`, etc.):**
   - `string[]` / collections of `string` expose `HasElement(string)`,
     `HasAnyElement(params ReadOnlySpan<string>)`, and
     `HasAllElements(params ReadOnlySpan<string>)` (rendering `?`, `?|`, `?&` on the array
     `jsonb` node), plus `IsNull`, `IsNotNull`, and `ContainsJson`.
   - Other collections (e.g., `List<Pin>`) emit opaque `JsonColumn<TEntity, TDocument>` at root
     and emit no nested descriptor field when nested — **never** `HasKey`/`HasAnyKey`/
     `HasAllKeys` (element lambda `Any(...)` is deferred; see Not built).
8. **Dictionaries (`Dictionary<string, TValue>`, `IReadOnlyDictionary<string, TValue>`, etc.):**
   emit `HasKey(string)`, `HasAnyKey(params ReadOnlySpan<string>)`,
   `HasAllKeys(params ReadOnlySpan<string>)`, `IsNull`, `IsNotNull`, `ContainsJson`, and
   `Entry(string key)` returning a typed child descriptor when `TValue` is statically known.
   When `TValue` cannot be inferred (e.g., `Dictionary<string, object>`,
   `Dictionary<string, JsonElement>`, or stopped at a cycle/limit), root dictionaries emit
   `JsonObjectColumn<TEntity, TDocument>` and nested dictionaries emit `JsonObjectPath<TEntity>`
   (preserving `HasKey*`, `ContainsJson`, `IsNull`, and `IsNotNull` without `Entry`).
   Dictionaries with non-`string` keys emit opaque `JsonColumn` at root and no nested descriptor,
   reporting `TORP0218`.
9. **Polymorphism and extension data:** `[JsonPolymorphic]` / `[JsonDerivedType]` exposes only
   base-type common members statically (derived-only members are not guaranteed on every row).
   `[JsonExtensionData]` marks dynamic keys not known at compile time. Both emit non-blocking
   `TORP0217`; callers use `HasKey`, `Contains`, or `ContainsJson`.
10. **Cycle detection, DAG reuse, and safety caps:**
    - Track an ancestor `ITypeSymbol` stack while expanding both object and dictionary graphs.
      On an object back-edge (e.g., `Node.Parent`), expansion stops, the member emits
      `JsonObjectPath<TEntity>` (`HasKey*`, `ContainsJson`, `IsNull`, `IsNotNull`), and
      non-blocking `TORP0212` is reported. Collection back-edges (`List<Node>`) are already
      omitted as non-string collections. Dictionary cycles, depth limit (`8`), and instance cap
      (`256`) also emit `TORP0212` and fall back to `JsonObjectColumn` / `JsonObjectPath`.
    - **Bottom-up structural deduplication (strict DAG, zero `.cctor` cycles, no `CS0101`):**
      emitting one class per CLR subtype alone breaks when the same type appears at different
      depths (depth `1` vs depth `7`), when the `256`-instance cap truncates a second branch
      mid-way (leaving non-null fields uninitialized), on mutual cycles across roots
      (`A -> B -> C -> A` causing cyclic `.cctor` / `TypeInitializationException`), or when
      two namespaces share a simple name (`Billing.Address` vs `Shipping.Address`, `CS0101`).
      Instead, expand each path with an ancestor stack (breaking back-edges), depth cap (`8`),
      and total expanded-instance cap (`256` per `jsonb` column); truncated or cyclic branches
      simply omit the omitted member fields (zero `null!`) and emit non-blocking `TORP0212`
      once. Then deduplicate descriptor classes **bottom-up**, keying each emitted `sealed
      class` by `(columnName, fullyQualifiedClrType, isRoot, ordered (memberName, wireName,
      emittedChildType))`. Class names are deterministic and collision-free (column name +
      sanitized fully-qualified CLR type name + ordinal suffix when multiple structural shapes
      exist, skipping both root fields on `<Entity>Columns` and the class's own member names to
      avoid `CS0102` and `CS0542`). Identical emitted shapes still share one class, and because
      every class references only child classes emitted strictly below it, the emitted class
      graph is strictly acyclic.
11. **Duplicate wire names and descriptor collisions:**
    - Descriptor member names derive from the **CLR member name** (matching ADR-0011 Decision 1,
      where SQL column overrides do not rename descriptors), **not** from `[JsonPropertyName]`.
    - Two serializable members on a type resolving to the same JSON wire key under the active
      policy report `TORP0215` (`Error`).
    - Root-level collisions on `<Entity>Columns` keep **`TORP0040`** (ADR-0011 Decision 6).
      Collisions inside nested JSON descriptor types report **`TORP0214`** (`Error`), naming
      both sources. The reserved set on every generated descriptor type is:
      `Contains`, `ContainsJson`, `HasKey`, `HasAnyKey`, `HasAllKeys`, `HasElement`,
      `HasAnyElement`, `HasAllElements`, `Entry`, `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `In`,
      `Like`, `IsNull`, `IsNotNull`, `Asc`, `Desc`, `Name`, `Of`, `Generated`, `Shape`,
      `Ordinal`, `__column`, `__path`, all `object` members (`Equals`, `GetHashCode`, `GetType`,
      `ToString`, `MemberwiseClone`, `Finalize`, `ReferenceEquals`), and the enclosing descriptor
      class name (avoiding `CS0542`). Constructor parameters use `__shape`, `__ordinal`,
      `__typeInfo`, and `__path`, and constructor field assignments are `this.`-qualified so DTO
      properties named `path`, `shape`, `ordinal`, `typeInfo`, `_column`, or `_path` compile
      without collision. Colliding with a root field of `<Entity>Columns` (`CS0102`) applies to
      the **generated descriptor class names** declared directly inside `<Entity>Columns` and is
      prevented automatically by the column-qualified class-naming scheme above (while `TORP0214`
      covers member names inside each descriptor class).
12. **Visibility of nested exposed types:**
    `JsonbSchema` carries an equatable `bool AllExposedTypesArePublic` (forwarded by
    `JsonbConversion.AllExposedTypesArePublic`) covering the root document type and every CLR
    type named in a public descriptor signature (e.g., enum `TValue` on `JsonScalarPath` /
    `JsonStringEnumPath`), so `MappingReader.Jsonb` and `EntityMap.CriteriaIsPublic` downgrade
    `<Entity>Columns` to `internal` when any exposed type is `internal`. If a nested member's
    CLR type is inaccessible even to generated code (`private`, `protected`, `file`, checked via
    `TypeAccessibility.IsVisibleToGeneratedCode`), omit its typed descriptor and report
    non-blocking `TORP0218` rather than emitting uncompilable code.
13. **Half-typed code resilience and non-blocking tag:**
    Every extraction path guards against error types (`TypeKind.Error`), missing attribute
    arguments, and unbound symbols, never throws from the generator (which would trigger
    `CS8785` and drop every generated file), and stores only value-equal equatable schema
    records (`EquatableArray<...>`) in `EntityMap` so Roslyn incremental caching stays exact.
    Every `Info` diagnostic (`TORP0210`, `TORP0211`, `TORP0212`, `TORP0216`, `TORP0217`,
    `TORP0218`, `TORP0219`) **must** set `customTags: [PipelineDiagnostic.NonBlockingTag]` so
    `MappingReader` (`MappingReader.cs`, L2508–L2511) does not treat it as blocking.

### Wire-name validation for PostgreSQL literals

A resolved JSON path segment must not be `null` or contain `\0` (which PostgreSQL forbids in
`jsonb` strings, `22P05`); `\0` is rejected at compile time by `TORP0213` and at runtime by
`ArgumentException`. Empty string `""` and whitespace `"   "` **are** valid JSON object keys
and must **not** be rejected via `IsNullOrWhiteSpace`. Single quotes are escaped as `''` when
rendered (Decision 3).

## Decision 2: Public criteria DSL on `<Entity>Columns`

### Alternatives evaluated

- **Option A — Generated nested typed path descriptors:**
  `OrderColumns.Payload.Customer.Tier.Eq("gold")`,
  `OrderColumns.Payload.Attempts.Gt(3)`,
  `OrderColumns.Payload.Contains(probe)`.
- **Option B — Lambda path selectors:**
  `OrderColumns.Payload.Path(p => p.Customer.Tier).Eq("gold")`.

| Criterion | Generated nested descriptors (A) | Lambda path selectors (B) |
|---|---|---|
| Compile-time safety | Invalid names fail normal C# member resolution; `[JsonIgnore]` and unsupported leaves simply do not exist. | Needs either runtime `Expression<Func<T, TLeaf>>` (late runtime failures for ignored/unsupported members) or Roslyn interceptors. |
| Allocation cost | **0 B** to navigate `Payload.Customer.Tier`: `public readonly` instance fields initialized once inside the singleton `Payload` graph with `EntityShape`, ordinal, and prebuilt `string[]` path segments; only the returned `Criterion<TEntity>` allocates (same as `Column<T, V>`). (`Entry(string key)` allocates a copied path array.) | `Expression<Func<...>>` allocates an expression tree on every call; interceptors avoid runtime trees only at concrete static call sites, failing for generic helpers or stored delegates. |
| IDE discoverability | Dot-completion lists every valid wire member, its exact operators (`Like` on text, `HasElement` on `string[]`, `Entry` on dicts), and hides ignored members. | IntelliSense shows `[JsonIgnore]` members, methods, casts, and indexers that fail later. |
| Incremental Roslyn cost | Emitted once per mapped `jsonb` column from equatable schema metadata inside `ColumnsEmitter`; edits outside the document/context hit cache. | Interceptors must scan every call site in every syntax tree of every consumer project on each edit. |
| Zero-reflection / AOT | 100% static code, zero `Expression<T>`, zero `MethodInfo`, zero trimming warnings. | `Expression<T>` relies on reflection/expression APIs hostile to Native AOT; interceptors are complex and fragile across assemblies. |

**Recommendation: Option A — generated nested typed path descriptors on `<Entity>Columns`.**
It matches Torpor's core design from ADR-0011 ("no lambda, operator overload or string
member-path API", zero reflection, generated typed descriptors beside `<Stem>Persistence`).

### API sketch

```csharp
// Emitted inside OrderColumns (OrderMapping.Columns.g.cs):
// Nested fields are `public readonly` INSTANCE fields (never `static readonly`, which triggers
// CS0176 when accessed via OrderColumns.Payload.Customer.Tier). Descriptor classes are
// deduplicated bottom-up by (column, qualified CLR type, emitted member shapes) so the class
// graph is a strict DAG with deterministic, collision-free names (no CS0101 / CS0102).
public static readonly Payload_Shop_OrderPayloadJsonColumn Payload =
    Payload_Shop_OrderPayloadJsonColumn.Generated(
        OrderPersistence.CriteriaShape,
        4,
        static () => global::Shop.AppJsonContext.Default.OrderPayload
    );

public sealed class Payload_Shop_OrderPayloadJsonColumn
{
    private readonly global::Torpor.Sessions.Queries.Criteria.JsonObjectColumn<
        global::Shop.Order,
        global::Shop.OrderPayload
    > __column;

    private Payload_Shop_OrderPayloadJsonColumn(
        global::Torpor.Sql.EntityShape __shape,
        int __ordinal,
        global::System.Func<global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<global::Shop.OrderPayload>> __typeInfo
    )
    {
        this.__column = global::Torpor.Sessions.Queries.Criteria.JsonObjectColumn<
            global::Shop.Order,
            global::Shop.OrderPayload
        >.Generated(__shape, __ordinal, __typeInfo);
        this.Customer = Payload_Shop_CustomerProfileJsonPath.Generated(__shape, __ordinal, ["customer"]);
        this.Attempts = global::Torpor.Sessions.Queries.Criteria.JsonScalarPath<global::Shop.Order, int>
            .Generated(
                __shape,
                __ordinal,
                ["attempts"],
                global::Torpor.Sql.Syntax.JsonScalarType.Int32,
                static (value, sink) => sink.Add<int>(value)
            );
        this.Tags = global::Torpor.Sessions.Queries.Criteria.JsonStringArrayPath<global::Shop.Order>
            .Generated(__shape, __ordinal, ["tags"]);
    }

    public readonly Payload_Shop_CustomerProfileJsonPath Customer;
    public readonly global::Torpor.Sessions.Queries.Criteria.JsonScalarPath<global::Shop.Order, int> Attempts;
    public readonly global::Torpor.Sessions.Queries.Criteria.JsonStringArrayPath<global::Shop.Order> Tags;

    public global::Torpor.Sql.EntityShape Shape => __column.Shape;
    public int Ordinal => __column.Ordinal;
    public global::Torpor.Sql.MappedName Name => __column.Name;
    public global::Torpor.Sql.MappedName Of(string alias) => __column.Of(alias);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> Contains(
        global::Shop.OrderPayload probe
    ) => __column.Contains(probe);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> ContainsJson(
        string rawJson
    ) => __column.ContainsJson(rawJson);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> HasKey(
        string key
    ) => __column.HasKey(key);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> HasAnyKey(
        params global::System.ReadOnlySpan<string> keys
    ) => __column.HasAnyKey(keys);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> HasAllKeys(
        params global::System.ReadOnlySpan<string> keys
    ) => __column.HasAllKeys(keys);
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> IsNull() =>
        __column.IsNull();
    public global::Torpor.Sessions.Queries.Criteria.Criterion<global::Shop.Order> IsNotNull() =>
        __column.IsNotNull();

    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
    public static Payload_Shop_OrderPayloadJsonColumn Generated(...) => new(...);
}

// Consumer usage:
var gold = await session.Query<Order>()
    .Where(OrderColumns.Payload.Customer.Tier.Eq("gold"))
    .Where(OrderColumns.Payload.Attempts.Gt(3))
    .Where(OrderColumns.Payload.Tags.HasElement("vip"))
    .Where(OrderColumns.Payload.Customer.HasKey("tier"))
    .Where(OrderColumns.Payload.Contains(new OrderPayload
    {
        Customer = new CustomerInfo { Tier = "gold" },
    }))
    .OrderBy(OrderColumns.Payload.Attempts.Desc())
    .OrderBy(OrderColumns.Id.Asc())
    .Skip(0)
    .Take(20)
    .ListAsync(cancellationToken);

// Raw JSON containment probe:
var tagged = await session.Query<Order>()
    .Where(OrderColumns.Payload.ContainsJson("""{"customer":{"tier":"gold"}}"""))
    .ListAsync(cancellationToken);

// Dynamic dictionary keys (copies path segments; validates non-null and no '\0'):
var region = await session.Query<Order>()
    .Where(OrderColumns.Payload.Labels.HasKey("region"))
    .Where(OrderColumns.Payload.Labels.Entry("region").Eq("eu"))
    .ListAsync(cancellationToken);

// Composes with Restrictions, IsNull/IsNotNull, and ordinary columns:
var filtered = session.Query<Order>()
    .Where(Restrictions.Or(
        OrderColumns.Payload.Customer.Tier.IsNull(),
        OrderColumns.Payload.Customer.Tier.In("gold", "platinum")
    ))
    .Where(OrderColumns.Status.Eq(OrderStatus.Placed));
```

### Runtime descriptor hierarchy (`Torpor.Sessions.Queries.Criteria`)

All constructors are closed (`private protected` on unsealed `JsonColumn<TEntity, TDocument>`
and `JsonScalarPath<TEntity, TValue>`, `private` on every sealed descriptor) and generated code
calls `[EditorBrowsable(EditorBrowsableState.Never)] Generated(...)` factories, matching
ADR-0011 Decision 1 (no external subclassing or construction seam):

- **`JsonColumn<TEntity, TDocument>`** (root descriptor base; `private protected` constructor,
  with three sealed subtypes below): holds `EntityShape`, `Ordinal`, and a
  `Func<JsonTypeInfo<TDocument>>` (cached lazily on first `Contains` call to avoid
  static-initializer-order cycles; a factory returning `null` throws `InvalidOperationException`
  without caching the failure). Exposes `Shape`, `Ordinal`, `Name` (`MappedName`),
  `Of(string alias)` (`MappedName`), `Contains(TDocument)`, `ContainsJson(string)`, `IsNull()`,
  and `IsNotNull()`.
  - **`JsonObjectColumn<TEntity, TDocument>`**: sealed object-root descriptor (composed by
    generated root object wrappers, and emitted directly for empty objects or string-key
    dictionaries whose value type cannot be inferred) adding `HasKey(string)`,
    `HasAnyKey(params ReadOnlySpan<string>)`, and `HasAllKeys(params ReadOnlySpan<string>)`.
  - **`JsonDictionaryColumn<TEntity, TDocument, TEntry>`**: sealed dictionary-root descriptor
    (`Dictionary<string, TValue>`, `IReadOnlyDictionary<string, TValue>`, etc. — valid `AsJsonb`
    roots per ADR-0027 D3; `JsonbStorageReader.cs:L112-L114` rejects only collections of provider
    types, not `KeyValuePair<string, TValue>`). Exposes `HasKey*` and `Entry(string key)` when
    `TKey == string` and `TValue` is inferable; when `TKey != string`, emits opaque `JsonColumn`
    plus non-blocking `TORP0218`.
  - **`JsonStringArrayColumn<TEntity, TDocument>`**: sealed string-collection root descriptor
    adding `HasElement*` instead of `HasKey*`.
  - Non-string-collection roots (e.g., `List<Pin>`) and unknown-shape static `JsonTypeInfo<T>`
    roots (`TORP0211`) emit opaque `JsonColumn<TEntity, TDocument>` without `HasKey*` or
    `HasElement*`.
- **`JsonObjectPath<TEntity>`**: standalone sealed nested object-path descriptor (composed by
  generated nested object wrappers, and emitted directly for cycle/depth-truncated objects or
  nested string-key dictionaries whose value type cannot be inferred) exposing `Shape`,
  `Ordinal`, `IsNull()`, `IsNotNull()`, `ContainsJson(string)`, `HasKey(string)`,
  `HasAnyKey(...)`, and `HasAllKeys(...)`.
- **Generated nested object descriptor** (sealed class emitted inside `<Entity>Columns` via
  bottom-up structural deduplication keyed by `(columnName, fullyQualifiedClrType, isRoot,
  ordered (memberName, wireName, emittedChildType))`, composing `JsonObjectPath<TEntity>` and
  exposing child descriptors as `public readonly` **instance** fields initialized once with
  extended `string[]` path prefixes; forwards `Shape`, `Ordinal`, `IsNull()`, `IsNotNull()`,
  `ContainsJson(string)`, `HasKey(string)`, `HasAnyKey(...)`, and `HasAllKeys(...)`).
- **`JsonScalarPath<TEntity, TValue>`** (non-nullable `TValue`, matching ADR-0011 Decision 1
  so `Eq(null)` fails to compile): `Generated(...)` takes a non-nullable `JsonScalarType` and
  `Action<TValue, ParameterSink>`
  (mirroring `Column.cs:L17`) so widening (`byte`/`sbyte`/`short` -> `sink.Add<short>`,
  `ushort`/`int` -> `int`, `uint`/`long` -> `long`) runs without boxing or reflection.
  Exposes `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `In(params ReadOnlySpan<TValue>)`, `IsNull`,
  `IsNotNull`, `Asc`, `Desc`.
- **`JsonTextPath<TEntity>`** (string leaves): extends scalar operators with `Like(string)`
  (raw provider pattern).
- **`JsonStringEnumPath<TEntity, TEnum>`** (`where TEnum : struct, Enum`, string-backed enum
  leaves): `Generated(...)` takes `Action<TEnum, ParameterSink>` (mapping enum values to wire
  labels, honoring `[JsonStringEnumMemberName]`, and throwing `ArgumentOutOfRangeException` on
  undefined enum values such as `(Status)999`). Exposes `Eq(TEnum)`, `Ne(TEnum)`,
  `In(params ReadOnlySpan<TEnum>)`, `Like(string rawPattern)`, `IsNull()`, and `IsNotNull()` —
  no `Lt`/`Le`/`Gt`/`Ge` or `Asc`/`Desc`.
- **`JsonStringArrayPath<TEntity>`** (`string[]` / string collection leaves): `HasElement`,
  `HasAnyElement`, `HasAllElements`, `IsNull`, `IsNotNull`, `ContainsJson`.
- **`JsonDictionaryPath<TEntity, TEntry>`** (`Dictionary<string, TValue>`): `HasKey`,
  `HasAnyKey`, `HasAllKeys`, `IsNull`, `IsNotNull`, `ContainsJson`, and `Entry(string key)`
  (validates non-null and no `'\0'`; allows `""` and `"   "`; returns a descriptor copying
  `[.. _path, key]`, so `Entry` allocates a small path array per call — unlike static path
  navigation).
- **No `Eq(null)` and null/span guards:** consistent with ADR-0011 Decision 1; defensive runtime
  guards throw `ArgumentNullException` for `null` scalar arguments (`Eq`, `HasKey`, `HasElement`,
  `Entry`, `Contains`, `ContainsJson`, `Like`, etc.) and `null` reference elements inside
  `In(...)`, and throw `ArgumentException` for `null` or `'\0'` elements inside `HasAnyKey` /
  `HasAllKeys` / `HasAnyElement` / `HasAllElements` spans and for `'\0'` in scalar keys or
  segments. Passing `(string[]?)null` to a `params ReadOnlySpan<string>` parameter converts to
  an empty span and renders `ARRAY[]::text[]`.
- **Shape ownership check:** every JSON criterion and order validates
  `ReferenceEquals(ownerShape, compiledShape)` via `Criterion<TEntity>.ValidateShape`
  (`Criterion.cs`, L19–L25) before rendering or executing.

### Composition across Torpor's query surfaces

- **`ICriteria<TEntity>` (`ISession.Query<T>()`):** unchanged interface; `Where`, `OrderBy`,
  `Skip`, `Take`, `Fetch`, `SetLockMode`, `SetReadOnly`, `List`, `UniqueResult`, and `Count`
  (sync and async) accept JSON criteria and orders with no new methods on `ICriteria<TEntity>`.
- **`IStatelessSession.Query<T>()`:** works automatically because `StatelessCriteria<TEntity>`
  (`StatelessCriteria.cs`, L20–L173) delegates to the same `CriteriaDefinition<TEntity>`.
- **Multi-tenancy (ADR-0013):** `CriteriaRenderContext.Filter`
  (`CriteriaRenderContext.cs`, L21–L34) appends the mandatory tenant predicate with
  `Conjunction` after user predicates, so tenant isolation applies identically.
- **`SessionContext` (`[Aggregate]` / `[Query]`, ADR-0023):**
  - Hand-written repository methods in partial repository classes compose
    `<Entity>Columns.Payload...` directly against `this.<session>.Query<T>()`.
  - Signature queries (`SignatureQueryBinder.cs`) remain flat-column equality filters and do
    **not** infer JSON paths from parameter names.
  - **`ContextEntity.Of` (`ContextEntity.cs`, L71)** restricts `IsComparable` to
    `column.Descriptor is CriteriaDescriptor.Column or CriteriaDescriptor.TextColumn`, keeping
    `IsComparable` `false` for `CriteriaDescriptor.JsonColumn`.
  - `ColumnConversion` exposes virtual `CriteriaDescriptor` and `NonComparabilityReason`
    (overridden by `JsonbConversion`), forwarded through `CriteriaColumn` and `ContextColumn` so
    `SignatureQueryBinder` emits an accurate `TORP0082` naming `jsonb` and pointing to
    `<Entity>Columns.<Column>` without hardcoding the ADR-0016 version message.
  - `ColumnsShapeTests` (`ColumnsShapeTests.cs`) checks comparable flat descriptors alongside
    JSON descriptors.
  - Native `[Sql]` templates (`SqlTemplateBinder.cs`, L225–L246) keep resolving
    `{Entity.Payload}` unchanged because placeholder lookup does not gate on `IsComparable`
    (unlike whole-component refusal at L252–L270).

## Decision 3: Supported operations and exact PostgreSQL SQL rendering

### Path extraction and canonical syntax

Torpor chooses **`->` chaining ending in `->>`** (for text extraction) or **`->`** (for `jsonb`
sub-document extraction) over `#>` / `#>>`:

- Depth 1 text: `"payload"->>'tier'`
- Depth 2 text: `"payload"->'customer'->>'tier'`
- Depth 2 `jsonb`: `"payload"->'customer'`

Reasons: universally readable, matches EF Core / Npgsql output, keeps B-tree expression index
definitions intuitive, and avoids PostgreSQL `text[]` literal escaping (`{a,b,"c,d"}`).
`PostgreSqlDialect.WriteLiteral` emits single-quoted `'...'` literals (doubling `'`) and
switches to `E'...'` (doubling both `\` and `'`) whenever a segment contains `\`, rather than
relying on `standard_conforming_strings`. `""` and `"   "` are valid segments; `\0` is rejected
at compile time (`TORP0213`) and at runtime (`ArgumentException`).

**Plan-cache trade-off for `Entry(string key)`:** because dictionary keys become quoted SQL
literals inside the path expression, unbounded distinct keys passed to `Entry(key)` produce
distinct SQL texts and distinct prepared-statement cache entries in PostgreSQL (and miss
`CriteriaCommandShape`'s single-slot cache). A future overload taking a single-level parameter
(`-> $1` / `->> $1`) can avoid plan-cache growth if consumers query high-cardinality dynamic
keys.

`PostgreSqlDialect.WriteOperand` (`PostgreSqlDialect.cs`, L555–L567) already wraps every
operand other than `ColumnReference` and `ParameterReference` in parentheses, so extraction
expressions compose safely with `=`, `<>`, `<`, `<=`, `>`, `>=`, `LIKE`, `IN`, `IS NULL`,
`IS NOT NULL`, `@>`, `?`, `?|`, and `?&`.

### Scalar comparisons and neutral `JsonScalarType` casts

`JsonPathExtract` carries a neutral `JsonScalarType?` enum (never `DatabaseTypeName`, because
`PostgreSqlDialect.WriteDatabaseType` at L755–L764 calls `writer.WriteIdentifier`, which would
emit invalid `::"integer"` / `::"double precision"` raising `42704`, and leaks provider names
into the neutral AST). `PostgreSqlDialect` writes each cast keyword raw:

| `JsonScalarType` | CLR leaf types | PostgreSQL cast expression | Parameter binding |
|---|---|---|---|
| `null` (`AsText: true`) | `string`, string-backed enum | `("payload"->'customer'->>'tier')` | `sink.Add<string>(v)` |
| `Int16` | `byte`, `sbyte`, `short`, numeric enum (`byte`/`sbyte`/`short`) | `(("payload"->>'code')::smallint)` | `sink.Add<short>(v)` |
| `Int32` | `ushort`, `int`, numeric enum (`ushort`/`int`) | `(("payload"->>'attempts')::integer)` | `sink.Add<int>(v)` |
| `Int64` | `uint`, `long`, numeric enum (`uint`/`long`) | `(("payload"->>'seq')::bigint)` | `sink.Add<long>(v)` |
| `Decimal` | `decimal` | `(("payload"->>'total')::numeric)` | `sink.Add<decimal>(v)` |
| `Float32` | `float` | `(("payload"->>'ratio')::real)` | `sink.Add<float>(v)` |
| `Float64` | `double` | `(("payload"->>'score')::double precision)` | `sink.Add<double>(v)` |
| `Boolean` | `bool` | `(("payload"->>'active')::boolean)` | `sink.Add<bool>(v)` |
| `Guid` | `Guid` | `(("payload"->>'refId')::uuid)` | `sink.Add<Guid>(v)` |
| `DateTimeOffset` | `DateTimeOffset` | `(("payload"->>'createdAt')::timestamptz)` | `sink.Add<DateTimeOffset>(v)` |
| `DateTime` | `DateTime` | `(("payload"->>'when')::timestamptz)` (see caveat) | `sink.Add<DateTime>(v)` |
| `DateOnly` | `DateOnly` | `(("payload"->>'dueDate')::date)` | `sink.Add<DateOnly>(v)` |
| `TimeOnly` | `TimeOnly` | `(("payload"->>'at')::time)` | `sink.Add<TimeOnly>(v)` |

**Precision and `DateTime` caveats:**

- **7-digit vs 6-digit fractional seconds:** `System.Text.Json` serializes `TimeOnly`,
  `DateTime`, and `DateTimeOffset` with up to 7 fractional digits (100 ns .NET ticks), whereas
  PostgreSQL `time`, `timestamp`, and `timestamptz` store 6 digits (microseconds) and round on
  cast. `Eq` against a value with non-zero 100 ns ticks can therefore mismatch or collide after
  rounding; document this clearly and test it in Slice 4.
- **`DateTime` `Kind` hazard:** Npgsql 11 on a plain slim data source maps `DateTimeKind.Utc` to
  `timestamptz`, while `DateTimeKind.Unspecified` binds as `timestamp` (without throwing) and
  PostgreSQL implicitly coerces it to `timestamptz` using the session `TimeZone` GUC — matching
  under `UTC` and missing under `America/Sao_Paulo`. Prefer `DateTimeOffset` (see Open Question
  6).
- **`TimeSpan` dropped (`TORP0218`):** `System.Text.Json` formats `TimeSpan` using `"c"`
  (e.g., `"2.03:04:05"`), which PostgreSQL rejects in `::interval` with `22007`. Applications
  that query durations must use a custom ISO-8601 converter or native SQL.

**SQL `NULL`, missing keys, and JSON `null`:**

- `->>` yields SQL `NULL` in **all three** cases: the `jsonb` column is SQL `NULL`, a path
  segment is missing, or the leaf holds JSON `null`.
- `IsNull()` renders `("payload"->'customer'->>'tier') IS NULL` (matches all three).
- `IsNotNull()` renders `("payload"->'customer'->>'tier') IS NOT NULL` (present and non-null).
- `HasKey("tier")` renders `("payload"->'customer') ? $1`, which returns **`true`** even
  when the stored value is `{"tier": null}`. If an intermediate segment (`'customer'`) is
  missing or JSON `null`, `"payload"->'customer'` is SQL `NULL`, so `NULL ? $1` yields SQL
  `NULL` (falsy in `WHERE`; beware `NOT (NULL)` is `NULL`, not `true`).
- On dirty rows, PostgreSQL's `?` operator also matches a **JSON string scalar** equal to the
  key (`'"gold"'::jsonb ? 'gold'` is `true`), not only object keys and string array elements.
- Distinguishing JSON `null` from a missing key (`jsonb_typeof(...) = 'null'`) is deferred
  (see Not built).

**Invalid-cast runtime errors (`22P02`):**

- If a stored row contains `{"attempts": "abc"}` or `{"attempts": 3.0}` and a query casts
  `("payload"->>'attempts')::integer`, PostgreSQL raises SQLSTATE `22P02`
  (`invalid_text_representation`). JSON `null` (`{"attempts": null}`) yields `NULL::integer`
  = SQL `NULL` without raising `22P02`.
- PostgreSQL's planner does **not** guarantee `WHERE` predicate evaluation order, so combining
  `HasKey("attempts")` AND `Attempts.Gt(3)` does **not** prevent `22P02` on dirty rows. Guarding
  with `CASE WHEN jsonb_typeof(...) = 'number' ...` would defeat B-tree expression indexes and
  is not emitted.

### Document and sub-document containment (`@>`)

- `OrderColumns.Payload.Contains(probe)` serializes `probe` via
  `JsonbDocuments.Serialize(probe, typeInfo)` (zero reflection, exact same `JsonTypeInfo<T>`
  as storage) and binds it with `sink.AddWithDatabaseType(json, JsonbDocuments.DatabaseType)`
  (`"jsonb"`). It works on a plain `NpgsqlSlimDataSourceBuilder` with neither
  `EnableDynamicJson()` nor `EnableArrays()`.
- `ContainsJson(string rawJson)` skips serialization and binds `rawJson` directly with
  `sink.AddWithDatabaseType(rawJson, JsonbDocuments.DatabaseType)`. PostgreSQL rejects invalid
  JSON syntax with `22P02`. Values never enter SQL text.
- Rendered SQL (using `WriteOperand` consistently): `"payload" @> $1` (root) and
  `("payload"->'customer') @> $1` (nested). Note that PostgreSQL uses a root `GIN` index for
  `"payload" @> $1`, **not** for `("payload"->'customer') @> $1` (see Decision 5).
- For `Contains(TDocument)` on a C# type with `required` or non-nullable properties that default
  to non-null values, note that `JsonSerializer.Serialize` emits default values too (e.g.,
  `Attempts = 0` matches only rows where `attempts` is `0`). Setting
  `DefaultIgnoreCondition = WhenWritingDefault` or using `ContainsJson` avoids unintentional
  filters, with the `TORP0219` caveat on non-nullable value types.

### Key and string-array element existence (`?`, `?|`, `?&`)

- `HasKey(string key)` / `HasElement(string value)`: `"payload" ? $1` (or on a nested
  `jsonb` expression via `WriteOperand`: `("payload"->'tags') ? $1`).
- `HasAnyKey(params ReadOnlySpan<string>)` / `HasAnyElement(...)`:
  - Empty span renders `"payload" ?| ARRAY[]::text[]` (returns `false` on non-null rows and
    `NULL` on SQL `NULL` / missing paths, matching PostgreSQL semantics).
  - Non-empty span renders `"payload" ?| ARRAY[$1, $2]::text[]`.
- `HasAllKeys(params ReadOnlySpan<string>)` / `HasAllElements(...)`:
  - Empty span renders `"payload" ?& ARRAY[]::text[]` (returns `true` on non-null JSON values
    and `NULL` on SQL `NULL` / missing paths — faithfully matching PostgreSQL `NULL::jsonb ?&
    '{}'::text[]` = `NULL`, unlike `NOT (FALSE)` which would return `true` even on SQL `NULL`
    rows!).
  - Non-empty span renders `"payload" ?& ARRAY[$1, $2]::text[]`.

**Why `ARRAY[$1, $2]::text[]` instead of `AddArray<string>`:**
`ParameterSink` (`ParameterSink.cs`, L33–L53) does not currently wrap `AddArray<T>`, and
`NpgsqlParameterBinder.AddArray<T>` (`NpgsqlParameterBinder.cs`, L112; remarks L100–L102)
requires `NpgsqlSlimDataSourceBuilder.EnableArrays()`. Using `ARRAY[$1, $2]::text[]` binds
ordinary `string` parameters via `sink.Add<string>(key)`, keeps a plain
`NpgsqlSlimDataSourceBuilder` working out of the box (matching ADR-0027's zero-setup
requirement and ADR-0011's `IN` parameter list), and honors PostgreSQL's 65,535-parameter
limit. (Open Question 2 asks whether to optionally switch to `AddArray<string>`.)

**Why `?` does not need escaping:**
Torpor defines only `PlaceholderStyle.Positional` (`$1`) and `PlaceholderStyle.Named` (`@p0`)
(`PlaceholderStyle.cs`, L7–L14); `PlaceholderWriter.cs` and `SqlTextWriter.cs` never scan or
rewrite `?`. Npgsql sends `$1` directly over the PostgreSQL extended protocol without
JDBC-style `?` rewriting. Torpor must **not** emit `jsonb_exists`, `jsonb_exists_any`, or
`jsonb_exists_all`: PostgreSQL's `GIN jsonb_ops` operator class indexes the operators `?`,
`?|`, and `?&`, **not** those functions. (A future JDBC/ODBC-style `?`-placeholder driver
would require its own dialect handling.)

### Ordering (`OrderBy` with `Asc()` / `Desc()`)

`OrderColumns.Payload.Attempts.Asc()` / `.Desc()` passed to `OrderBy(Order<TEntity>)` emits:

```sql
ORDER BY (("payload"->>'attempts')::integer) ASC
```

and `DESC` respectively. Default PostgreSQL null ordering applies (`NULLS LAST` for `ASC`,
`NULLS FIRST` for `DESC`), matching ADR-0011 Decision 2. Explicit `NULLS FIRST`/`LAST` and
collation remain deferred.

## Decision 4: `Torpor.Sql.Syntax` and `IJsonSqlDialect` capability interface

### Alternatives evaluated

| Aspect | Required methods on `ISqlDialect` | Optional `IJsonSqlDialect` capability interface |
|---|---|---|
| Existing dialects | Breaks every external dialect, `DelegatingDialect`, `QuotingDialect`, and `BracketDialect` (ADR-0006 requires no defaults). | **Zero break** to `ISqlDialect` or any existing dialect — matches `IColumnArrayUpdateDialect` (ADR-0004 `#142`). |
| Missing-support behavior | Compile error in every dialect, even databases without JSON operators. | `NotSupportedException` at render time naming the dialect and node (same as `ColumnArrayUpdateStatement.Accept`, L89–L101), before any DB command runs. |
| Dialect author reminder | Immediate compile error on upgrade. | Opt-in: dialect authors must discover and implement `IJsonSqlDialect` when adding JSON support. |
| `PublicSyntaxContractTests` | Works unchanged. | Add `typeof(IJsonSqlDialect)` to `dialectInterfaces` (`PublicSyntaxContractTests.cs`, L215): preserves ADR-0006 Decision 1's exact 1:1 abstract-`Write`-per-concrete-node, no-default-implementation invariant across both interfaces. |

**Recommendation: optional `IJsonSqlDialect` capability interface in `Torpor.Sql.Syntax`**,
following the exact precedent of `IColumnArrayUpdateDialect` (`IColumnArrayUpdateDialect.cs`,
L20–L29). Pre-1.0 Torpor already chose a capability interface for PostgreSQL-specific
`unnest` updates; JSONB extraction/containment/existence belongs in the same pattern, and
future SQL Server (`JSON_VALUE`), MySQL (`JSON_EXTRACT`), or SQLite (`json_extract`) dialects
can opt in cleanly.

### AST types (`Torpor.Sql.Syntax`)

All nodes are `sealed`, have `private` constructors, validating static factories, and
`Accept(SqlTextWriter)` dispatching to `IJsonSqlDialect` (throwing `NotSupportedException` if
`writer.Dialect is not IJsonSqlDialect`). Every child node (`Target`, `Column`, `Probe`,
`Key`, `Keys[i]`, `Expression`) dispatches through `Accept(writer)` (or `WriteOperand`, which
calls `Accept(writer)`) so dialect decorators observe every nested node:

- **`JsonScalarType` enum:** `Int16`, `Int32`, `Int64`, `Decimal`, `Float32`, `Float64`,
  `Boolean`, `Guid`, `DateTimeOffset`, `DateTime`, `DateOnly`, `TimeOnly`.
- **`JsonPathExtract : SqlExpression`** — `(ColumnReference Column, ReadOnlySpan<string> Path,
  bool AsText, JsonScalarType? ScalarType)`. Validation: `column` non-null; `path` non-empty
  and contains no `null` or `'\0'` segment (`""` and `"   "` allowed); if `scalarType` is
  non-null, `Enum.IsDefined(scalarType)` and `asText == true`. Composes directly inside
  existing `Equality`, `Inequality`, `LessThan`, `LessThanOrEqual`, `GreaterThan`,
  `GreaterThanOrEqual`, `Like`, `InPredicate`, `IsNull`, `IsNotNull`, `Conjunction`,
  `Disjunction`, and `Negation`.
- **`JsonContains : SqlExpression`** — `(SqlExpression Target, ParameterReference Probe)` for
  `@>`. Validation: non-null operands; if `target is JsonPathExtract extract`,
  `extract.AsText == false`.
- **`JsonHasKey : SqlExpression`** — `(SqlExpression Target, ParameterReference Key)` for `?`.
  Validation: non-null operands; if `target is JsonPathExtract extract`,
  `extract.AsText == false`.
- **`JsonHasAnyKey : SqlExpression`** and **`JsonHasAllKeys : SqlExpression`** —
  `(SqlExpression Target, ReadOnlySpan<ParameterReference> Keys)` for `?|`, `?&`. Validation:
  non-null `target`, no `null` elements in `keys` (empty `keys` allowed to emit
  `ARRAY[]::text[]`), and if `target is JsonPathExtract extract`, `extract.AsText == false`.
- **`AscendingJsonOrder : SqlOrder`** and **`DescendingJsonOrder : SqlOrder`** — wrap a
  `JsonPathExtract` (`expression` non-null, `expression.AsText == true`) so `AscendingOrder` /
  `DescendingOrder` (which hold `ColumnReference`) and `ISqlDialect` stay unbroken.

**Decorator contract and test dialects:**
`DelegatingDialect` (`tests/Torpor.Tests/Sql/Syntax/DelegatingDialect.cs`) implements both
`ISqlDialect` and `IJsonSqlDialect` (delegating each node via `Inner.Write(node, writer)` —
never `node.Accept(writer)`, matching `ISqlDialect`'s decorator rule) so tests verify decorator
dispatch through every child `Accept(writer)`. `QuotingDialect`
(`tests/Torpor.Tests/Sql/Syntax/QuotingDialect.cs`) and `BracketDialect`
(`tests/Torpor.Samples.Tests/Dialects/BracketDialect.cs`) intentionally remain `ISqlDialect`-only
to prove zero breaking change and verify `NotSupportedException` at render time.

### Integration with criteria, rendering cache, and binder

- `CriteriaDescriptor` (`CriteriaDescriptor.cs`, L4–L8) gains `JsonColumn`; `ContextEntity.Of`
  (L71) restricts `IsComparable` to `CriteriaDescriptor.Column or CriteriaDescriptor.TextColumn`.
- `Order<TEntity>` (`Order.cs`, L9–L29) gains an internal JSON path variant so `Syntax()`
  emits `AscendingJsonOrder` / `DescendingJsonOrder`.
- `CriteriaRenderContext` (`CriteriaRenderContext.cs`, L9–L45) and `CriteriaCommandShape`
  (`CriteriaCommandShape.cs`, L8–L36) require **no structural change**: each
  `CriteriaDefinition` is immutable, so parameter indices for `ARRAY[$1, $2]::text[]` are
  fixed for that definition's cached SQL text.
- `IParameterBinder` (`IParameterBinder.cs`) and `ParameterSink` (`ParameterSink.cs`) require
  **no new members**: `@>` uses `AddWithDatabaseType(..., JsonbDocuments.DatabaseType)`, keys
  use `Add<string>`, and typed scalar leaves use `Add<T>` (widened per Decision 3).

## Decision 5: PostgreSQL 17/18 indexing guide

| Generated SQL form | `GIN jsonb_ops` | `GIN jsonb_path_ops` | B-tree expression index | Notes |
|---|---|---|---|---|
| `"payload" @> $1` | Yes | **Yes (smaller/faster)** | No | `$1` bound as `jsonb` (`DataTypeName = "jsonb"`). |
| `("payload"->'sub') @> $1` | No (root index) | No (root index) | No | Needs an expression GIN index on `("payload"->'sub')`, or rewrite as root `Contains`. |
| `"payload" ? $1` | **Yes** | No | No | `jsonb_path_ops` does **not** index `?`, `?|`, or `?&`. |
| `"payload" ?| ARRAY[$1, $2]::text[]` | **Yes** | No | No | Must use operators, not `jsonb_exists_any(...)`. |
| `"payload" ?& ARRAY[$1, $2]::text[]` | **Yes** | No | No | Must use operators, not `jsonb_exists_all(...)`. |
| `("payload"->'tags') ? $1` | No (root index) | No (root index) | No | Needs expression GIN index on `("payload"->'tags')`. |
| `("payload"->'customer'->>'tier') = $1` | No | No | **Yes** | Match exact expression text and collation. |
| `("payload"->'customer'->>'tier') IS NULL` | No | No | **Yes** | PostgreSQL B-tree indexes include `NULL`. |
| `(("payload"->>'attempts')::integer) > $1` | No | No | **Yes** | Must include the exact `::integer` cast. |
| `ORDER BY (("payload"->>'attempts')::integer)` | No | No | **Yes** | Matches `ASC`/`DESC` and default `NULLS` order. |
| `("payload"->>'tier') LIKE $1` | No | No | Prefix only (`text_pattern_ops`) | Leading wildcard `%x` requires trigram (`pg_trgm`) GIN. |
| `(("payload"->>'createdAt')::timestamptz) >= $1` | No | No | **Rejected (`42P17`)** | `text::timestamptz`/`::timestamp`/`::date` are `STABLE` (depend on `TimeZone`/`DateStyle`), not `IMMUTABLE`. |

Example DDL:

```sql
-- Containment (@>) plus key/element existence (?, ?|, ?&):
CREATE INDEX ix_orders_payload_gin
    ON orders USING gin (payload jsonb_ops);

-- Containment (@>) only, typically smaller and faster:
CREATE INDEX ix_orders_payload_path_gin
    ON orders USING gin (payload jsonb_path_ops);

-- Nested array element existence (("payload"->'tags') ? $1):
CREATE INDEX ix_orders_tags_gin
    ON orders USING gin ((payload->'tags') jsonb_ops);

-- Scalar equality, IS NULL, and ordering:
CREATE INDEX ix_orders_customer_tier
    ON orders ((payload->'customer'->>'tier'));

-- Typed numeric range and ordering:
CREATE INDEX ix_orders_attempts
    ON orders (((payload->>'attempts')::integer));
```

Slice 4 executes and `EXPLAIN`s the five core index forms above (`GIN jsonb_ops` `@>` and `?`,
expression `GIN` on `payload->'tags' ?`, text B-tree on `payload->'customer'->>'tier'`, and
`::integer` cast B-tree on `(payload->>'attempts')::integer`) against live PostgreSQL 17/18
using the exact SQL rendered by `CriteriaDefinition<JsonbCriteriaOrder>` (under a transaction
with `SET LOCAL enable_seqscan = off;`), plus volatility checks confirming `42P17` for
`::timestamptz`, `::timestamp`, `::date`, and `::interval` (`::time` is omitted because
PostgreSQL accepts `text::time` as immutable when no timezone applies). For B-tree indexing
timestamps stored in `jsonb`, applications must **not** rely on variable-width ISO-8601
lexicographic order (`"2026-01-01T00:00:00Z" > "2026-01-01T00:00:00.5Z"` in ASCII because
`'Z'` = 90 > `'.'` = 46); instead, format UTC strings with **fixed-width** fractional digits
(e.g., always 6 digits `yyyy-MM-ddTHH:mm:ss.ffffffZ`) or use an application-defined
`IMMUTABLE` expression wrapper in PostgreSQL.

## Deviations from NHibernate (and comparison with EF Core / Npgsql)

| Behavior | NHibernate | EF Core + Npgsql | Torpor | Reason |
|---|---|---|---|---|
| Typed JSON path API | None (custom `IUserType`, `SqlRestriction`, dialect functions) | LINQ over `ToJson()` owned types | Generated nested descriptors on `<Entity>Columns` | Zero reflection, AOT-safe, IDE-discoverable, matches ADR-0011 |
| Path metadata source | N/A | EF model metadata (`HasJsonPropertyName`) | Roslyn scan of `JsonSerializerContext` attributes | No second schema declaration; stays in sync with `System.Text.Json` |
| Containment | Raw SQL | `EF.Functions.JsonContains` | `Contains(T)` / `ContainsJson(string)` | Reuses `JsonTypeInfo<T>` with zero reflection and `DataTypeName = "jsonb"` |
| Key / element existence | Raw SQL | `JsonExists`, `JsonExistsAny`, `JsonExistsAll` | `HasKey`, `HasAnyKey`, `HasAllKeys`, `HasElement*` | Clear PostgreSQL semantics; `ARRAY[$1, $2]::text[]` avoids requiring `EnableArrays()` |
| Invalid cast on dirty JSON | Provider/SQL error | Provider/SQL error (`22P02`) | Propagates `22P02` | `CASE` guards would break B-tree expression indexes |
| Dialect extension | Dialect class hierarchy | Provider query translator | `IJsonSqlDialect` capability interface | Matches `IColumnArrayUpdateDialect` (ADR-0004 `#142`); zero break to `ISqlDialect` |
| Signature queries | N/A | N/A | Flat columns only (`TORP0082` names JSON reason) | Nested paths belong in criteria/repository methods |

## Diagnostics (`TORP0210`–`TORP0229`)

Registered in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md` and documented in
`docs/guide/diagnostics-reference.md` (with `TORP0220`–`TORP0229` reserved for follow-up JSON
slices). All new diagnostics use category `Torpor.Mapping`. Every `Info` rule declares
`customTags: [PipelineDiagnostic.NonBlockingTag]` (matching `TORP0136`), because `MappingReader`
checks `NonBlockingTag`, not `DiagnosticSeverity`.

| Code | Severity | Meaning |
|---|---|---|
| `TORP0210` | Info (non-blocking) | Custom `JsonConverter`, custom `JsonConverterAttribute` subclass, `JsonConverterFactory`, or `ReferenceHandler.Preserve` wire shape cannot be inferred statically; no nested path descriptors emitted for the member/document. |
| `TORP0211` | Info (non-blocking) | Non-context static `JsonTypeInfo<T>` metadata; naming policy and options cannot be read statically, so only root `Contains` / `ContainsJson` / `IsNull` / `IsNotNull` are emitted. |
| `TORP0212` | Info (non-blocking) | Recursive/cyclic object or dictionary type, depth limit (`8`), or expanded-instance cap (`256` per column) reached; descriptor expansion stops at the back-edge/limit. |
| `TORP0213` | Error | Unreadable or invalid JSON attribute argument on context or document (non-constant `[JsonPropertyName]` / `[JsonStringEnumMemberName]`, NUL in property/enum name, invalid `JsonSerializerDefaults` / `JsonIgnoreCondition`, unreadable `[JsonConverter(...)]`, or unsupported `JsonKnownNamingPolicy` outside `0..5`). |
| `TORP0214` | Error | Generated nested JSON path descriptor member name collides with another member, a reserved descriptor member (incl. `Of`, `Generated`, `__column`, `__path`, `object` members), or the enclosing class name (`CS0542`). Root-level field collisions keep `TORP0040`; descriptor-class vs root-field collisions (`CS0102`) and suffixed self-collisions (`CS0542`) are prevented by `UniqueJsonDescriptorClassName`. |
| `TORP0215` | Error | Two serializable members on a document type (incl. `new`-shadowing) or two enum members (`[JsonStringEnumMemberName]`) resolve to the same JSON wire name. |
| `TORP0216` | Info (non-blocking) | String-serialized enum uses `[Flags]`, an empty enum, duplicate underlying values, a mismatched `JsonStringEnumConverter<TOther>`, or a custom `JsonStringEnumConverter` subclass (which stops root inference when listed in `Converters`); no typed scalar comparison descriptor emitted. |
| `TORP0217` | Info (non-blocking) | Document or member uses `[JsonPolymorphic]` / `[JsonDerivedType]` or `[JsonExtensionData]`; derived/extension keys are not statically enumerated (use `HasKey`, `Contains`, or `ContainsJson`). |
| `TORP0218` | Info (non-blocking) | Unsupported or inaccessible root/nested leaf type (`TimeSpan`, `ulong`, `ulong` enum, `char`, `Uri`, `System.Version`, `JsonElement`, `JsonDocument`, `JsonNode`/`JsonObject`/`JsonArray`/`JsonValue`, `byte[]`, `Half`, `Int128`, `UInt128`, `object`, interface/delegate/type-parameter/`ref struct`, root or nested non-`string`-key dictionary, or `private`/`protected`/`file` nested type). |
| `TORP0219` | Info (non-blocking) | `WhenWritingDefault` applies to a non-nullable value type; default values (e.g., `0`, `false`) are omitted from JSON, so `Eq(default)` misses them, `IsNull()` matches them, and `HasKey` returns `false`. |
| `TORP0220`–`TORP0229` | Reserved | Held for follow-up JSON slices (`jsonpath` `@?`/`@@`, array `Any(...)`, `jsonb_set`, `IsJsonNull`). |

Existing diagnostic updated (no new ID): `TORP0082` in `SignatureQueryBinder.cs` (L173–L182)
replaces the hardcoded ADR-0016 message with the column's actual non-comparability reason
(naming `jsonb` documents and pointing to `<Entity>Columns`).

## Implementation slices and verification gates

Each behavioral test is written and observed failing before implementation.

1. **Syntax & `IJsonSqlDialect` (`feat(sql)`):** add `IJsonSqlDialect`, `JsonScalarType`,
   `JsonPathExtract`, `JsonContains`, `JsonHasKey`, `JsonHasAnyKey`, `JsonHasAllKeys`,
   `AscendingJsonOrder`, `DescendingJsonOrder`, and `PostgreSqlDialect` implementations (raw
   cast keywords, never `WriteDatabaseType`; `WriteOperand` parenthesization; factory checks
   for `\0` / empty path / `AsText` invariants). Gate: unit tests for every node (both
   `Positional` `$1` and `Named` `@p0`, `""`/`"   "` keys, quoting/escaping, empty
   `ARRAY[]::text[]`, operator precedence, `DelegatingDialect` implementing `IJsonSqlDialect`
   and verifying decorator delegation through every child `Accept(writer)`,
   `NotSupportedException` on `QuotingDialect`/`BracketDialect`), and updated
   `PublicSyntaxContractTests` (no break to `ISqlDialect`).
2. **Criteria runtime descriptors (`feat(criteria)`):** add closed `JsonColumn<TEntity,
   TDocument>` (with `Generated` factory and `Func<JsonTypeInfo<TDocument>>` resolver),
   `JsonScalarPath<TEntity, TValue>`, `JsonTextPath<TEntity>`,
   `JsonStringEnumPath<TEntity, TEnum>`, `JsonStringArrayPath<TEntity>`,
   `JsonDictionaryPath<TEntity, TEntry>`, internal JSON `Criterion<TEntity>` nodes, and
   `Order<TEntity>` JSON variant. Gate: fake ADO.NET tests covering SQL text, parameter order,
   narrow/unsigned integer widening (no `uint` -> `xid`), `DataTypeName = "jsonb"`, empty
   `IN` / `HasAnyKey` / `HasAllKeys`, shape ownership guard, immutable branching, `Count`,
   `IStatelessSession`, tenant predicate composition, and 0 B static navigation allocation test.
3. **Generator schema extraction & emission (`feat(mapping)`):** extend `JsonbStorageReader`
   (or sibling `JsonbSchemaReader`), `JsonbConversion` (nested visibility flag),
   `CriteriaDescriptor`, `CriteriaColumn`, `ColumnsEmitter` (bottom-up structurally
   deduplicated descriptor classes with column-qualified names, `public readonly` instance
   fields, and typed `Action<TValue, ParameterSink>` delegates), `GeneratedNameConflicts`,
   `ContextEntity.Of` (L71 `IsComparable` guard), `SignatureQueryBinder` (`TORP0082`), and
   `ColumnsShapeTests` (L52). Gate: naming-policy parity tests against
   `System.Text.Json.JsonNamingPolicy.*`, golden generated code tests (verifying no `CS0176`,
   no `CS0542`, no `CS0102`), diamond-DAG reuse test, incremental cache reuse tests,
   half-typed source resilience tests (no `CS8785`), and every diagnostic
   `TORP0210`–`TORP0219` (verifying `NonBlockingTag` on `Info` rules) + `TORP0082`.
4. **Live PostgreSQL 17/18 scenarios, Native AOT, and benchmarks:** run shared scenarios under
   JIT and Native AOT (zero IL/trimming warnings) on a plain `NpgsqlSlimDataSourceBuilder`
   (no `EnableDynamicJson`, no `EnableArrays()`): scalar comparisons and casts (incl.
   7-digit vs 6-digit microsecond rounding on `TimeOnly`/`DateTimeOffset` and `DateTime` `Kind`
   behavior), missing vs JSON `null` vs SQL `NULL`, empty `HasAllKeys([])` on SQL `NULL` rows,
   dirty-row `?` on string scalars, `22P02` error propagation, `Contains`/`ContainsJson`,
   `HasKey`/`HasAnyKey`/`HasAllKeys`, `string[]` elements, dictionaries (incl. `""`/`"   "`
   keys), `OrderBy` + paging, tenant-scoped queries, `IStatelessSession.Query<T>()`, and
   `EXPLAIN` (five core index forms derived from `CriteriaDefinition<JsonbCriteriaOrder>`) plus
   volatility checks (`42P17` for `::timestamptz`, `::timestamp`, `::date`, and `::interval`).
   Gate: BenchmarkDotNet microbenchmark confirming 0 B static descriptor navigation and comparing
   containment vs expression-indexed scalar queries.
5. **Docs:** update `docs/specification.md`, `docs/guide/mapping.md`,
   `docs/guide/diagnostics-reference.md` (with `DiagnosticsReferenceTests` passing), and
   `docs/adr/0027-jsonb-columns.md` cross-reference.

## Consequences and not built

**Consequences:**

- Zero breaking change to `ISqlDialect`, `IParameterBinder`, `ParameterSink`, `ICriteria<T>`,
  or existing `AsJsonb` storage mappings.
- Additive public types in `Torpor.Sql.Syntax` (`IJsonSqlDialect`, `JsonScalarType`, and 7
  nodes) and `Torpor.Sessions.Queries.Criteria` (JSON descriptor types).
- `MappingGenerator` gains document-graph analysis for `AsJsonb` columns, increasing work
  only for assemblies with `AsJsonb` mappings; bottom-up deduplicated descriptor classes and
  equatable models keep generated output compact, acyclic, and incrementally cached.
- Generated `<Entity>Columns` becomes a larger source contract when documents contain deeply
  nested types; renaming a CLR document property renames the corresponding descriptor
  (intentional compile-time safety).

**Not built in #106:**

- JSON projections (selecting a single JSON sub-field into a DTO without hydrating the row).
- Partial in-database updates (`jsonb_set`, `jsonb_strip_nulls`).
- SQL/JSON `jsonpath` predicates (`@?`, `@@`, `jsonb_path_query`).
- Array element predicate lambdas (`Tags.Any(...)`, object-array filtering).
- `jsonb_typeof` / explicit `IsJsonNull()` distinguishing JSON `null` from a missing key.
- Narrowing `[JsonDerivedType]` subclasses in typed path descriptors.
- `TimeSpan` (`::interval`) comparisons without an ISO-8601 converter.
- Parameterized dynamic dictionary key lookup (`-> $1` / `->> $1`).
- `AsJson` (PostgreSQL `json` column type).
- Explicit `NULLS FIRST`/`LAST` and custom collation on JSON `OrderBy`.
- Signature-query (`[Aggregate]`) parameter binding directly into nested JSON paths.

## Open questions for the owner

> Owner approved all recommended defaults below on `2026-12-21` (kept as the decision record).

1. **Nested descriptor severity for uninferable custom converters / static `JsonTypeInfo<T>`:**
   keep `TORP0210`, `TORP0211`, `TORP0212`, `TORP0216`, `TORP0217`, `TORP0218`, `TORP0219` at
   non-blocking `Info` (`NonBlockingTag`, never breaks existing `TreatWarningsAsErrors`
   builds), or make them `Warning`?
   *Recommended default:* **non-blocking `Info`** (matching `TORP0136`'s `NonBlockingTag`
   pattern).
2. **`?|` / `?&` parameter binding:** emit `ARRAY[$1, $2]::text[]` (works on a plain
   `NpgsqlSlimDataSourceBuilder` without `EnableArrays()`) or add `ParameterSink.AddArray<T>`
   and emit `$1::text[]` (one parameter regardless of key count, requires `EnableArrays()`)?
   *Recommended default:* **`ARRAY[$1, $2]::text[]`** so plain slim data sources stay plugin-
   and option-free.
3. **Max expansion depth / instance cap for acyclic nested objects:** fixed caps (`8` depth,
   `256` instances per column), or expose an optional `AsJsonb(metadata, maxPathDepth: ...)`
   DSL overload?
   *Recommended default:* fixed caps of **`8` depth / `256` instances** in Slice 3; add an
   overload only if a consumer hits them.
4. **Dictionary `Entry(string key)` / `HasKey(string key)` with `DictionaryKeyPolicy`:** accept
   the raw wire key as written, or apply `DictionaryKeyPolicy` automatically at runtime?
   *Recommended default:* **raw wire key** (no hidden string allocation or policy surprise).
5. **Opt-in toggle on `AsJsonb`?** Always generate nested path descriptors for every `AsJsonb`
   column with a `JsonSerializerContext`, or require opting in (e.g., `AsJsonb(...).Queryable()`)
   to avoid emitting large `<Entity>Columns` files for storage-only documents?
   *Recommended default:* **always generate** (zero ceremony, matches `Column<T, V>`), keeping
   bottom-up descriptor deduplication, the cycle breaker, and the depth/instance caps.
6. **`DateTime` cast (`::timestamptz` vs omitting `DateTime`):** cast `DateTime` to
   `::timestamptz` (UTC expected; `Unspecified` has session `TimeZone` hazard), or omit
   `DateTime` from typed comparisons and encourage `DateTimeOffset`?
   *Recommended default:* **cast to `::timestamptz` for `DateTime`**, document that UTC is
   expected — verified in Slice 4 on Npgsql 11 slim data source (`DateTimeKind.Unspecified` binds
   as `timestamp` without throwing and coerces via the session `TimeZone` GUC).
