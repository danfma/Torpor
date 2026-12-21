# ADR-0037: Querying inside `jsonb` documents through generated criteria

- **Status:** Proposed
- **Date:** 2026-12-21
- **Issue:** #106 (Milestone `Mapping breadth`)
- **Diagnostics:** TORP0210 to TORP0229 (reserved; TORP0210 to TORP0218 assigned below,
  TORP0219 to TORP0229 held for follow-up JSON slices)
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
- **Amends (upon acceptance):** ADR-0027 Decision 8 (replaces empty criteria exclusion with
  typed JSONB path, containment, existence, and ordering descriptors); ADR-0011 Decisions 1, 2,
  and 5 (adds JSON descriptor types and JSON `SqlOrder` nodes); ADR-0023 (gives `TORP0082` a
  conversion-supplied refusal reason for non-comparable columns).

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
  `JsonSerializerContext`; `HiddenContextOf` (L250) diagnoses inaccessible contexts
  (`TORP0121`); `StaticMemberOf` (L267) accepts any accessible static field or property typed
  `JsonTypeInfo<T>`. `AttributedTypeOf` (L339) and `SerializableTypeOf` (L365) inspect
  `[JsonSerializable]` attributes only to check `TypeInfoPropertyName` / default names against
  the document type. Nothing reads `[JsonSourceGenerationOptions]`, `[JsonPropertyName]`,
  `[JsonIgnore]`, nested member schemas, or converters.
- **Conversion model (`JsonbConversion.cs`).**
  `src/Torpor.Generators/Mapping/Documents/JsonbConversion.cs` (L14–L15) stores
  `(Metadata, Document, IsStruct)`, sets `DatabaseTypeExpression` to
  `JsonbDocuments.DatabaseType` (L35), binds through
  `sink.AddWithDatabaseType(..., JsonbDocuments.DatabaseType)` (L50–L54), and explicitly
  disables criteria via `public override bool AllowsCriteria => false;` (L24).
- **Runtime serialization (`JsonbDocuments.cs`).**
  `src/Torpor/Conversion/JsonbDocuments.cs` exposes `public const string DatabaseType = "jsonb"`
  (L23) and `Serialize<T>(T document, JsonTypeInfo<T> typeInfo)` (L35), plus `SerializeOrNull`
  (L46, L55) and UTF-8 snapshot helpers (`Capture` / `Matches`).
- **Criteria model and emission.**
  `ColumnConversion.AllowsCriteria` (`src/Torpor.Generators/Mapping/EntityMap.cs`, L737)
  defaults to `true`, forwarded by `MappedColumn.AllowsCriteria` (L674).
  `CriteriaColumn.Descriptor` (`src/Torpor.Generators/Mapping/CriteriaColumn.cs`, L18–L21)
  returns `null` when `Member.IsGeneratedVersion || !Column.AllowsCriteria`.
  `CriteriaDescriptor` (`src/Torpor.Generators/Mapping/CriteriaDescriptor.cs`, L4–L8) has only
  `Column` and `TextColumn`. `ColumnsEmitter`
  (`src/Torpor.Generators/Mapping/Emission/ColumnsEmitter.cs`, L7–L132) skips `null`
  descriptors and is invoked from `MappingPipeline.cs` (L242). `GeneratedNameConflicts`
  (`src/Torpor.Generators/Mapping/GeneratedNameConflicts.cs`, L16–L61) and `ContextEntity.Of`
  (`src/Torpor.Generators/Contexts/ContextEntity.cs`, L68–L77) both consume
  `EntityMap.CriteriaColumns` (`EntityMap.cs`, L87–L88).
  Note that `SignatureQueryBinder`
  (`src/Torpor.Generators/Contexts/Queries/Signatures/SignatureQueryBinder.cs`, L171–L180)
  hardcodes `"it is a database-generated version (ADR-0016)"` for `TORP0082` whenever
  `!column.IsComparable`, so referencing a `jsonb` column in a signature query currently emits
  a misleading reason.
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
  `AddArray<T>` (L52), `AddWithDatabaseType` (L70), and `AddNullWithDatabaseType` (L77).
  `ParameterSink` (`src/Torpor/Sql/Binding/ParameterSink.cs`, L47–L53) wraps `Add`, `AddNull`,
  `AddWithDatabaseType`, and `AddNullWithDatabaseType` — it does **not** wrap `AddArray<T>`.
  `NpgsqlParameterBinder` (`src/Torpor.Npgsql/Binding/NpgsqlParameterBinder.cs`) uses
  `PlaceholderStyle.Positional` (`$1`, L28). Its `AddWithDatabaseType` (L146–L157) binds
  `NpgsqlParameter<string>` with `DataTypeName = "jsonb"` on a plain slim data source, whereas
  `AddArray<T>` (L100–L102) **requires `NpgsqlSlimDataSourceBuilder.EnableArrays()`**.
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
  parenthesizes every operand other than `ColumnReference` and `ParameterReference`.
  `PublicSyntaxContractTests` (`tests/Torpor.Tests/Sql/Syntax/PublicSyntaxContractTests.cs`,
  L161–L254) pins the public type/member surface and checks that every method on
  `dialectInterfaces = [typeof(ISqlDialect), typeof(IColumnArrayUpdateDialect)]` (L215) is
  abstract and maps 1:1 to a concrete node.
  Existing test dialects (`DelegatingDialect.cs:L11`, `QuotingDialect.cs:L7`,
  `BracketDialect.cs:L13`) implement `ISqlDialect`.
- **Generator packaging and existing tests.**
  `Torpor.Generators` targets `netstandard2.0` (`src/Torpor.Generators/Torpor.Generators.csproj`,
  L7) with no `System.Text.Json` package reference, so it reads `System.Text.Json` attributes
  by symbol namespace and name just like `JsonbStorageReader`.
  The highest diagnostic ID in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md` is
  `TORP0136`, and ADR-0033 reserves `TORP0140`–`TORP0144`. No file in `src/` or `docs/`
  references `TORP0210`–`TORP0229`.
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

- **`PropertyNamingPolicy`:** supports every `JsonKnownNamingPolicy` constant:
  `Unspecified` (0), `CamelCase` (1), `SnakeCaseLower` (2), `SnakeCaseUpper` (3),
  `KebabCaseLower` (4), and `KebabCaseUpper` (5). The generator implements exact matching
  string transforms in `netstandard2.0` (verified by generator tests against
  `System.Text.Json.JsonNamingPolicy.*` on the test runtime). Any unknown integer value is
  `TORP0213`.
- **`DictionaryKeyPolicy`:** reads the same six `JsonKnownNamingPolicy` values. Because
  dictionary keys are supplied at runtime to `Entry(string key)` / `HasKey(string key)`, the
  policy is documented and handled explicitly (default: `Entry(key)` takes the wire key as
  passed; see Open Question 4 on transforming CLR keys automatically).
- **`DefaultIgnoreCondition`:** `Never`, `WhenWritingNull`, and `WhenWritingDefault` keep all
  descriptors on the type; omission at write time simply means `->>` returns SQL `NULL` and
  `?` returns `false` (see Decision 3).
- **`UseStringEnumConverter`:** when `true`, enums without a conflicting per-property or
  per-type `[JsonConverter]` are treated as string-serialized enums (member names, unless
  overridden by a future-supported attribute).
- **`PropertyNameCaseInsensitive`:** ignored for output naming; PostgreSQL `jsonb` keys are
  always case-sensitive.
- **`NumberHandling`:** `WriteAsString` does not block typed comparisons (PostgreSQL casts
  `"42"::integer` cleanly, and `@>` probes serialize through `JsonTypeInfo<T>`); numeric
  formatting edge cases are covered in Slice 4 tests.
- **`Converters` array on `[JsonSourceGenerationOptions]`:** if present and non-empty, any
  converter matching the document or member type prevents static inference for that type
  (`TORP0210`).
- **Non-context static `JsonTypeInfo<T>` (`StaticMemberOf`, L267):** the generator cannot see
  `JsonSerializerOptions` built in a static initializer at runtime. It emits only root
  `Contains`, `ContainsJson`, `HasKey`, `HasAnyKey`, `HasAllKeys`, `IsNull`, and `IsNotNull`
  (since `@>` serializes through the runtime `JsonTypeInfo<T>`) and reports `TORP0211` (`Info`).
- **Same CLR document type with two contexts:** because descriptors live on `<Entity>Columns`
  scoped to that column's `JsonbConversion.Metadata`, two entities mapping the same document
  type with `CamelCase` and `SnakeCaseLower` contexts each get their own exact wire names with
  zero collision or ambiguity.

### Member rules, converters, collections, and safety

For each object/record/struct type reachable from the document root, the generator walks
serializable instance properties (and fields marked `[JsonInclude]` or when
`IncludeFields = true` on `[JsonSourceGenerationOptions]`):

1. **`[JsonPropertyName("wire")]`:** overrides `PropertyNamingPolicy` with the exact literal
   string constant (non-constant or NUL-containing names report `TORP0213`).
2. **`[JsonIgnore]`:** omits the member when `Condition` is omitted or
   `JsonIgnoreCondition.Always`. `WhenWritingNull` and `WhenWritingDefault` keep the
   descriptor.
3. **`[JsonInclude]`:** includes non-public properties and fields. Generated descriptors do
   not read the CLR member at runtime; they only emit SQL path segments and bind probe values.
4. **Nested objects and structs (including `Nullable<T>`):** recurse into a nested descriptor
   type carrying the extended path prefix. Nullable reference and nullable struct properties
   still expose child descriptors (missing parent or JSON `null` parent evaluates to SQL
   `NULL` in PostgreSQL).
5. **Enums:**
   - Default (numeric): emits a typed numeric scalar descriptor using the enum's underlying
     integral cast (`::integer`, `::bigint`, `::smallint`) or refusing `ulong` if outside
     signed PostgreSQL range (`TORP0218`).
   - `JsonStringEnumConverter` / `JsonStringEnumConverter<TEnum>` with no custom naming-policy
     argument (or `UseStringEnumConverter = true`): emits a string-backed scalar descriptor
     (`Eq`, `Ne`, `In`, `Like`, `IsNull`, `IsNotNull`, `Asc`, `Desc`) binding the enum member
     name. `[Flags]` enums serialize as comma-separated strings and are refused for typed
     scalar comparison (`TORP0216`). Dynamic naming-policy arguments to
     `JsonStringEnumConverter` cannot be evaluated statically (`TORP0216`).
   - `[JsonStringEnumMemberName("...")]` (.NET 9+): honored when the argument is a constant
     string.
6. **Custom `[JsonConverter(typeof(...))]`:** if a converter (other than the recognized
   `JsonStringEnumConverter` forms above) applies to a member or nested type, its wire shape
   cannot be inferred statically. The generator emits **no** nested path descriptors for that
   member (root `HasKey`/`IsNull`/`IsNotNull` still work on the parent) and reports `TORP0210`
   at **`Info`** severity — not `Error`, so existing ADR-0027 mappings continue compiling
   under `TreatWarningsAsErrors`.
7. **Arrays and collections (`T[]`, `List<T>`, `IReadOnlyList<T>`, `HashSet<T>`, etc.):**
   - `string[]` / collections of `string` expose `HasElement(string)`,
     `HasAnyElement(params ReadOnlySpan<string>)`, and
     `HasAllElements(params ReadOnlySpan<string>)` (rendering `?`, `?|`, `?&` on the array
     `jsonb` node), plus `IsNull`, `IsNotNull`, and `ContainsJson`.
   - Other collections expose `IsNull`, `IsNotNull`, and `ContainsJson` (element lambda
     `Any(...)` is deferred; see Not built).
8. **Dictionaries (`Dictionary<string, TValue>`, `IReadOnlyDictionary<string, TValue>`, etc.):**
   emit `HasKey(string)`, `HasAnyKey(params ReadOnlySpan<string>)`,
   `HasAllKeys(params ReadOnlySpan<string>)`, `IsNull`, `IsNotNull`, `ContainsJson`, and
   `Entry(string key)` returning a typed child descriptor when `TValue` is statically known.
   Dictionaries with non-`string` keys emit no `Entry` / `HasKey` descriptor (`TORP0218`).
9. **Polymorphism and extension data:** `[JsonPolymorphic]` / `[JsonDerivedType]` exposes only
   base-type common members statically (derived-only members are not guaranteed on every row).
   `[JsonExtensionData]` marks dynamic keys not known at compile time. Both emit `TORP0217`
   (`Info`); callers use `HasKey`, `Contains`, or `ContainsJson`.
10. **Cycle detection and safety caps:** the generator tracks an ancestor `ITypeSymbol` stack
    while expanding a document graph. On a back-edge (e.g., `Node.Parent` or `Node.Children`),
    expansion stops, the member still offers `IsNull` / `IsNotNull` / `ContainsJson` (and
    parent `HasKey`), and `TORP0212` (`Info`) is reported. A hard depth cap (default: `8`)
    prevents runaway generated code size for very deep acyclic graphs (`TORP0212`).
11. **Duplicate wire names and descriptor collisions:** two serializable members resolving to
    the same JSON wire key under the active policy report `TORP0215` (`Error`). Two descriptors
    on the same container normalizing to the same C# identifier, or colliding with reserved
    descriptor members (`Contains`, `ContainsJson`, `HasKey`, `HasAnyKey`, `HasAllKeys`,
    `HasElement`, `HasAnyElement`, `HasAllElements`, `Entry`, `Eq`, `Ne`, `Lt`, `Le`, `Gt`,
    `Ge`, `In`, `Like`, `IsNull`, `IsNotNull`, `Asc`, `Desc`, `Name`, `Shape`, `Ordinal`),
    report `TORP0214` (`Error`).
12. **Half-typed code resilience:** every extraction path guards against error types
    (`TypeKind.Error`), missing attribute arguments, and unbound symbols, never throws from
    the generator (which would trigger `CS8785` and drop every generated file), and stores
    only value-equal equatable schema records (`EquatableArray<...>`) in `EntityMap` so
    Roslyn incremental caching stays exact.

### Wire-name validation for PostgreSQL literals

A resolved JSON path segment must not contain `\0` (which PostgreSQL forbids in `jsonb` strings
anyway, `22P05`); `\0` is rejected as `TORP0213`. Single quotes are escaped as `''` when
rendered (Decision 3).

## Decision 2: Public criteria DSL on `<Entity>Columns`

### Alternatives evaluated

Two shapes were compared for expressing typed paths on `<Entity>Columns`:

- **Option A — Generated nested typed path descriptors:**
  `OrderColumns.Payload.Customer.Tier.Eq("gold")`,
  `OrderColumns.Payload.Attempts.Gt(3)`,
  `OrderColumns.Payload.Contains(probe)`.
- **Option B — Lambda path selectors:**
  `OrderColumns.Payload.Path(p => p.Customer.Tier).Eq("gold")`.

| Criterion | Generated nested descriptors (A) | Lambda path selectors (B) |
|---|---|---|
| Compile-time safety | Invalid names fail normal C# member resolution; `[JsonIgnore]` and unsupported leaves simply do not exist. | Needs either runtime `Expression<Func<T, TLeaf>>` (late runtime failures for ignored/unsupported members) or Roslyn interceptors. |
| Allocation cost | **0 B** to navigate `Payload.Customer.Tier`: `static readonly` fields initialized once with `EntityShape`, ordinal, and prebuilt `string[]` path segments; only the returned `Criterion<TEntity>` allocates (same as `Column<T, V>`). | `Expression<Func<...>>` allocates an expression tree on every call; interceptors avoid runtime trees only at concrete static call sites, failing for generic helpers or stored delegates. |
| IDE discoverability | Dot-completion lists every valid wire member, its exact operators (`Like` on text, `HasElement` on `string[]`, `Entry` on dicts), and hides ignored members. | IntelliSense shows `[JsonIgnore]` members, methods, casts, and indexers that fail later. |
| Incremental Roslyn cost | Emitted once per mapped `jsonb` column from equatable schema metadata inside `ColumnsEmitter`; edits outside the document/context hit cache. | Interceptors must scan every call site in every syntax tree of every consumer project on each edit. |
| Zero-reflection / AOT | 100% static code, zero `Expression<T>`, zero `MethodInfo`, zero trimming warnings. | `Expression<T>` relies on reflection/expression APIs hostile to Native AOT; interceptors are complex and fragile across assemblies. |

**Recommendation: Option A — generated nested typed path descriptors on `<Entity>Columns`.**
It matches Torpor's core design from ADR-0011 ("no lambda, operator overload or string
member-path API", zero reflection, generated typed descriptors beside `<Stem>Persistence`).

### API sketch

```csharp
// Root JSONB column descriptor on OrderColumns (emitted in OrderMapping.Columns.g.cs):
public static readonly OrderPayloadJsonColumn Payload = new(OrderPersistence.CriteriaShape, 4);

// Scalar filtering and ordering inside nested objects:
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

// Raw JSON containment probe (useful for partial sub-document probes without
// constructing full required C# objects):
var tagged = await session.Query<Order>()
    .Where(OrderColumns.Payload.ContainsJson("""{"customer":{"tier":"gold"}}"""))
    .ListAsync(cancellationToken);

// Dynamic dictionary keys:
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

Keep the runtime helpers small, sealed, and non-extensible (matching ADR-0011 Decision 1):

- **`JsonColumn<TEntity, TDocument>`** (root descriptor base; `Contains(TDocument)` serializes
  via the column's `JsonTypeInfo<TDocument>` through `JsonbDocuments.Serialize`,
  `ContainsJson(string)`, `IsNull()`, `IsNotNull()`, `HasKey(string)`,
  `HasAnyKey(params ReadOnlySpan<string>)`, `HasAllKeys(params ReadOnlySpan<string>)`,
  `Name`, `Of(string alias)`).
- **Generated nested object descriptor** (sealed class inside `<Entity>Columns`, exposing
  nested fields as `public static readonly` descriptors with pre-allocated path segments;
  offers `IsNull()`, `IsNotNull()`, `ContainsJson(string)`, `HasKey(string)`,
  `HasAnyKey(...)`, `HasAllKeys(...)`).
- **`JsonScalarPath<TEntity, TValue>`** (non-nullable `TValue`, matching ADR-0011 Decision 1
  so `Eq(null)` fails to compile): `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`,
  `In(params ReadOnlySpan<TValue>)`, `IsNull`, `IsNotNull`, `Asc`, `Desc`.
- **`JsonTextPath<TEntity>`** (string and string-backed enum leaves): adds `Like(string)`.
- **`JsonStringArrayPath<TEntity>`** (`string[]` / string collection leaves): `HasElement`,
  `HasAnyElement`, `HasAllElements`, `IsNull`, `IsNotNull`, `ContainsJson`.
- **`JsonDictionaryPath<TEntity, TEntry>`** (`Dictionary<string, TValue>`): `HasKey`,
  `HasAnyKey`, `HasAllKeys`, `IsNull`, `IsNotNull`, `ContainsJson`, and `Entry(string key)`
  (returns a lightweight descriptor copying `[.. path, key]` defensively).
- **Visibility:** follows `EntityMap.CriteriaIsPublic` (`EntityMap.cs`, L70–L74). If any
  exposed document or nested member type is internal, `<Entity>Columns` becomes `internal`
  rather than failing compilation.
- **No `Eq(null)`:** consistent with ADR-0011 Decision 1; defensive runtime null guards still
  reject oblivious callers and null `IN` / `HasKey` / `HasAnyKey` / `HasAllKeys` elements.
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
  - `ContextColumn` / `SignatureQueryBinder` (L171–L180) must read the refusal reason from the
    model instead of hardcoding `"it is a database-generated version (ADR-0016)"`, so
    referencing a `jsonb` column in a signature query emits an accurate `TORP0082` message
    directing callers to a hand-written repository method using `<Entity>Columns.Payload...`.

## Decision 3: Supported operations and exact PostgreSQL SQL rendering

### Path extraction and canonical syntax

Torpor chooses **`->` chaining ending in `->>`** (for text extraction) or **`->`** (for `jsonb`
sub-document extraction) over `#>` / `#>>`:

- Depth 1 text: `"payload"->>'tier'`
- Depth 2 text: `"payload"->'customer'->>'tier'`
- Depth 2 `jsonb`: `"payload"->'customer'`

Reasons: universally readable, matches EF Core / Npgsql output, keeps B-tree expression index
definitions intuitive, and avoids PostgreSQL `text[]` literal escaping (`{a,b,"c,d"}`). Each
path segment is emitted as a single-quoted SQL string literal with `'` doubled to `''`
(relying on PostgreSQL's default `standard_conforming_strings = on`, default since 9.1; `\0`
is rejected at compile time by `TORP0213` and at runtime by `ArgumentException`).

`PostgreSqlDialect.WriteOperand` (`PostgreSqlDialect.cs`, L555–L567) already wraps every
operand other than `ColumnReference` and `ParameterReference` in parentheses, so extraction
expressions compose safely with `=`, `<>`, `<`, `<=`, `>`, `>=`, `LIKE`, `IN`, `IS NULL`, and
`IS NOT NULL`.

### Scalar comparisons and type casts

| CLR leaf type | PostgreSQL extraction expression | Parameter binding |
|---|---|---|
| `string`, string-backed enum | `("payload"->'customer'->>'tier')` | `sink.Add<string>(v)` |
| `short` | `(("payload"->>'code')::smallint)` | `sink.Add<short>(v)` |
| `int`, numeric `int` enum | `(("payload"->>'attempts')::integer)` | `sink.Add<int>(v)` |
| `long`, numeric `long` enum | `(("payload"->>'seq')::bigint)` | `sink.Add<long>(v)` |
| `decimal` | `(("payload"->>'total')::numeric)` | `sink.Add<decimal>(v)` |
| `float` | `(("payload"->>'ratio')::real)` | `sink.Add<float>(v)` |
| `double` | `(("payload"->>'score')::double precision)` | `sink.Add<double>(v)` |
| `bool` | `(("payload"->>'active')::boolean)` | `sink.Add<bool>(v)` |
| `Guid` | `(("payload"->>'refId')::uuid)` | `sink.Add<Guid>(v)` |
| `DateTimeOffset` | `(("payload"->>'createdAt')::timestamptz)` | `sink.Add<DateTimeOffset>(v)` |
| `DateTime` | `(("payload"->>'when')::timestamptz)` or `::timestamp` (see note) | `sink.Add<DateTime>(v)` |
| `DateOnly` | `(("payload"->>'dueDate')::date)` | `sink.Add<DateOnly>(v)` |
| `TimeOnly` | `(("payload"->>'at')::time)` | `sink.Add<TimeOnly>(v)` |
| `TimeSpan` | `(("payload"->>'duration')::interval)` | `sink.Add<TimeSpan>(v)` |

`DateTime` note: Npgsql treats `DateTimeKind.Utc` as `timestamptz` and `Unspecified`/`Local`
differently; unless the consumer prefers `DateTimeOffset`, `DateTime` predicates should cast to
`::timestamptz` for `Utc` and reject or document `Local`/`Unspecified` mismatch (Slice 4
verifies exact behavior on live PostgreSQL 17/18 and Npgsql 11).

**SQL `NULL`, missing keys, and JSON `null`:**

- `->>` yields SQL `NULL` in **all three** cases: the `jsonb` column is SQL `NULL`, a path
  segment is missing, or the leaf holds JSON `null`.
- `IsNull()` renders `("payload"->'customer'->>'tier') IS NULL` (matches all three).
- `IsNotNull()` renders `("payload"->'customer'->>'tier') IS NOT NULL` (present and non-null).
- `HasKey("tier")` renders `"payload"->'customer' ? $1`, which returns **`true`** even when
  the stored value is `{"tier": null}`. If an intermediate segment (`'customer'`) is missing
  or JSON `null`, `"payload"->'customer'` is SQL `NULL`, so `NULL ? $1` yields SQL `NULL`
  (falsy in `WHERE`; beware `NOT (NULL)` is `NULL`, not `true`).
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
- Rendered SQL: `"payload" @> $1` (root) or `"payload"->'customer' @> $1` (nested).
  Note that PostgreSQL uses a root `GIN` index for `"payload" @> $1`, **not** for
  `"payload"->'customer' @> $1` (see Decision 5).
- For `Contains(TDocument)` on a C# type with `required` or non-nullable properties that default
  to non-null values, note that `JsonSerializer.Serialize` emits default values too (e.g.,
  `Attempts = 0` matches only rows where `attempts` is `0`!). Setting
  `DefaultIgnoreCondition = WhenWritingDefault` or using `ContainsJson` avoids unintentional
  filters; this must be documented clearly in the guide.

### Key and string-array element existence (`?`, `?|`, `?&`)

- `HasKey(string key)` / `HasElement(string value)`: `"payload" ? $1` (or on nested
  `jsonb` expression: `("payload"->'tags') ? $1`).
- `HasAnyKey(params ReadOnlySpan<string>)` / `HasAnyElement(...)`:
  - Empty span renders `FALSE` with no parameters (matching `InPredicate` in ADR-0011).
  - Non-empty span renders `"payload" ?| ARRAY[$1, $2]::text[]`.
- `HasAllKeys(params ReadOnlySpan<string>)` / `HasAllElements(...)`:
  - Empty span renders `TRUE` (vacuous truth, matching PostgreSQL
    `col ?& '{}'::text[]` = `true`).
  - Non-empty span renders `"payload" ?& ARRAY[$1, $2]::text[]`.

**Why `ARRAY[$1, $2]::text[]` instead of `AddArray<string>`:**
`ParameterSink` (`ParameterSink.cs`, L1–L54) does not currently wrap `AddArray<T>`, and
`NpgsqlParameterBinder.AddArray<T>` (`NpgsqlParameterBinder.cs`, L100–L102) requires
`NpgsqlSlimDataSourceBuilder.EnableArrays()`. Using `ARRAY[$1, $2]::text[]` binds ordinary
`string` parameters via `sink.Add<string>(key)`, keeps a plain `NpgsqlSlimDataSourceBuilder`
working out of the box (matching ADR-0027's zero-setup requirement and ADR-0011's `IN`
parameter list), and honors PostgreSQL's 65,535-parameter limit. (Open Question 2 asks whether
to optionally switch to `AddArray<string>`.)

**Why `?` does not need escaping:**
Torpor defines only `PlaceholderStyle.Positional` (`$1`) and `PlaceholderStyle.Named` (`@p0`)
(`PlaceholderStyle.cs`, L7–L14); `PlaceholderWriter.cs` and `SqlTextWriter.cs` never scan or
rewrite `?`. Npgsql sends `$1` directly over the PostgreSQL extended protocol without
JDBC-style `?` rewriting. Torpor must **not** emit `jsonb_exists`, `jsonb_exists_any`, or
`jsonb_exists_all`: PostgreSQL's `GIN jsonb_ops` operator class indexes the operators `?`,
`?|`, and `?&`, **not** those functions. (A future JDBC/ODBC-style `?`-placeholder driver
would require its own dialect handling.)

### Ordering (`OrderBy` / `OrderByDesc`)

`OrderColumns.Payload.Attempts.Asc()` / `.Desc()` emits:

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
| `PublicSyntaxContractTests` | Works unchanged. | Add `typeof(IJsonSqlDialect)` to `dialectInterfaces` (`PublicSyntaxContractTests.cs`, L215): preserves the exact 1:1 abstract-`Write`-per-concrete-node, no-default-implementation invariant. |

**Recommendation: optional `IJsonSqlDialect` capability interface in `Torpor.Sql.Syntax`**,
following the exact precedent of `IColumnArrayUpdateDialect` (`IColumnArrayUpdateDialect.cs`,
L20–L29). Pre-1.0 Torpor already chose a capability interface for PostgreSQL-specific
`unnest` updates; JSONB extraction/containment/existence belongs in the same pattern, and
future SQL Server (`JSON_VALUE`), MySQL (`JSON_EXTRACT`), or SQLite (`json_extract`) dialects
can opt in cleanly.

### Proposed AST nodes (`Torpor.Sql.Syntax`)

All nodes are `sealed`, have `private` constructors, validating static factories, and
`Accept(SqlTextWriter)` dispatching to `IJsonSqlDialect` (throwing `NotSupportedException` if
`writer.Dialect is not IJsonSqlDialect`). Children always dispatch through `Accept(writer)` so
dialect decorators keep working:

- **`JsonPathExtract : SqlExpression`** — `(ColumnReference Column, ReadOnlySpan<string> Path,
  bool AsText, DatabaseTypeName? CastType)`. Composes directly inside existing `Equality`,
  `Inequality`, `LessThan`, `LessThanOrEqual`, `GreaterThan`, `GreaterThanOrEqual`, `Like`,
  `InPredicate`, `IsNull`, `IsNotNull`, `Conjunction`, `Disjunction`, and `Negation` — zero
  duplicated comparison nodes!
- **`JsonContains : SqlExpression`** — `(SqlExpression Target, ParameterReference Probe)` for
  `@>`.
- **`JsonHasKey : SqlExpression`** — `(SqlExpression Target, ParameterReference Key)` for `?`.
- **`JsonHasAnyKey : SqlExpression`** —
  `(SqlExpression Target, ReadOnlySpan<ParameterReference> Keys)` for `?|`.
- **`JsonHasAllKeys : SqlExpression`** —
  `(SqlExpression Target, ReadOnlySpan<ParameterReference> Keys)` for `?&`.
- **`AscendingJsonOrder : SqlOrder`** and **`DescendingJsonOrder : SqlOrder`** — wrap a
  `JsonPathExtract` so `AscendingOrder` / `DescendingOrder` (which hold `ColumnReference`) and
  `ISqlDialect` stay unbroken.
- **Empty `HasAllKeys` / `HasAllElements`:** represent via `Negation.Of(FalsePredicate.Create())`
  (`NOT (FALSE)`), avoiding an extra `TruePredicate` AST node.

### Integration with criteria, rendering cache, and binder

- `CriteriaDescriptor` (`CriteriaDescriptor.cs`, L4–L8) gains `JsonColumn` (or
  `CriteriaColumn` holds an optional `JsonbSchema` record produced by `JsonbConversion`).
- `Order<TEntity>` (`Order.cs`, L9–L29) gains an internal JSON path variant so `Syntax()`
  emits `AscendingJsonOrder` / `DescendingJsonOrder`.
- `CriteriaRenderContext` (`CriteriaRenderContext.cs`, L9–L45) and `CriteriaCommandShape`
  (`CriteriaCommandShape.cs`, L8–L36) require **no structural change**: each
  `CriteriaDefinition` is immutable, so parameter indices for `ARRAY[$1, $2]::text[]` are
  fixed for that definition's cached SQL text.
- `IParameterBinder` (`IParameterBinder.cs`) and `ParameterSink` (`ParameterSink.cs`) require
  **no new members**: `@>` uses `AddWithDatabaseType(..., JsonbDocuments.DatabaseType)`, keys
  use `Add<string>`, and typed scalar leaves use `Add<T>`.

## Decision 5: PostgreSQL 17/18 indexing guide

| Generated SQL form | `GIN jsonb_ops` | `GIN jsonb_path_ops` | B-tree expression index | Notes |
|---|---|---|---|---|
| `"payload" @> $1` | Yes | **Yes (smaller/faster)** | No | `$1` bound as `jsonb` (`DataTypeName = "jsonb"`). |
| `"payload"->'sub' @> $1` | No (root index) | No (root index) | No | Needs an expression GIN index on `("payload"->'sub')`, or rewrite as root `Contains`. |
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

Slice 4 will execute and `EXPLAIN` every index form above against live PostgreSQL 17/18
(including prepared-statement generic plans with `$1` and the `STABLE` cast check for
`::timestamptz`, `::timestamp`, and `::date`). For B-tree indexing timestamps stored in
`jsonb`, applications should store normalized UTC ISO-8601 strings (fixed precision) and
compare as text, or use an application-defined `IMMUTABLE` expression wrapper in PostgreSQL.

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

Confirmed unused on `72d3fbb` (highest allocated in `AnalyzerReleases.Unshipped.md` is
`TORP0136`; ADR-0033 holds `TORP0140`–`TORP0144`). All new diagnostics use category
`Torpor.Mapping`. `Info` is used for uninferable features so existing ADR-0027 mappings keep
compiling under `TreatWarningsAsErrors`.

| Code | Severity | Meaning |
|---|---|---|
| `TORP0210` | Info | Custom `JsonConverter` (or `[JsonSourceGenerationOptions(Converters = ...)]`) wire shape cannot be inferred statically; no nested path descriptors emitted for the member (root `Contains` / `HasKey` / `IsNull` / `IsNotNull` still work). |
| `TORP0211` | Info | Non-context static `JsonTypeInfo<T>` metadata; naming policy and options cannot be read statically, so only root `Contains` / `ContainsJson` / `HasKey` / `HasAnyKey` / `HasAllKeys` / `IsNull` / `IsNotNull` are emitted. |
| `TORP0212` | Info | Recursive/cyclic document type or depth limit (default `8`) reached; descriptor expansion stops at the back-edge/limit. |
| `TORP0213` | Error | Unreadable or invalid JSON attribute argument on context or document (non-constant `[JsonPropertyName]`, NUL in property name, unknown `JsonKnownNamingPolicy` integer value, unreadable `[JsonSourceGenerationOptions]` argument). |
| `TORP0214` | Error | Generated JSON path descriptor name collides with another member or a reserved descriptor member (names both sources). |
| `TORP0215` | Error | Two serializable members on a document type resolve to the same JSON wire property name under the active naming policy / `[JsonPropertyName]`. |
| `TORP0216` | Info | Enum uses `[Flags]` string representation or dynamic `JsonStringEnumConverter` naming policy that cannot be evaluated statically; no typed scalar comparison descriptor emitted. |
| `TORP0217` | Info | Document or member uses `[JsonPolymorphic]` / `[JsonDerivedType]` or `[JsonExtensionData]`; derived/extension keys are not statically enumerated (use `HasKey`, `Contains`, or `ContainsJson`). |
| `TORP0218` | Info | Unsupported nested leaf type for scalar comparison/ordering (e.g., `Uri`, `JsonElement`, `JsonNode`, `byte[]`, `Half`, `Int128`, `ulong` enum, non-`string`-key dictionary); no typed comparison descriptor emitted. |
| `TORP0219`–`TORP0229` | Reserved | Held for follow-up JSON slices (`jsonpath` `@?`/`@@`, array `Any(...)`, `jsonb_set`, `IsJsonNull`). |

Existing diagnostic updated (no new ID): `TORP0082` in `SignatureQueryBinder.cs` (L171–L180)
replaces the hardcoded ADR-0016 message with the column's actual non-comparability reason
(naming `jsonb` documents and pointing to `<Entity>Columns`).

## Implementation slices and verification gates

Each behavioral test is written and observed failing before implementation.

1. **Syntax & `IJsonSqlDialect` (`feat(sql)`):** add `IJsonSqlDialect`, `JsonPathExtract`,
   `JsonContains`, `JsonHasKey`, `JsonHasAnyKey`, `JsonHasAllKeys`, `AscendingJsonOrder`,
   `DescendingJsonOrder`, and `PostgreSqlDialect` implementations. Gate: unit tests for every
   node (both `Positional` `$1` and `Named` `@p0`, quoting/escaping, operator precedence,
   decorator delegation, `NotSupportedException` on non-JSON dialects), and updated
   `PublicSyntaxContractTests` (no break to `ISqlDialect` or existing test dialects).
2. **Criteria runtime descriptors (`feat(criteria)`):** add `JsonColumn<TEntity, TDocument>`,
   `JsonScalarPath<TEntity, TValue>`, `JsonTextPath<TEntity>`, `JsonStringArrayPath<TEntity>`,
   `JsonDictionaryPath<TEntity, TEntry>`, internal JSON `Criterion<TEntity>` nodes, and
   `Order<TEntity>` JSON variant. Gate: fake ADO.NET tests covering SQL text, parameter order,
   `DataTypeName = "jsonb"`, empty `IN` / `HasAnyKey` / `HasAllKeys`, shape ownership guard,
   immutable branching, `Count`, `IStatelessSession`, tenant predicate composition, and 0 B
   navigation allocation test.
3. **Generator schema extraction & emission (`feat(mapping)`):** extend `JsonbStorageReader`
   (or sibling `JsonbSchemaReader`), `JsonbConversion`, `CriteriaDescriptor`, `CriteriaColumn`,
   `ColumnsEmitter`, `GeneratedNameConflicts`, and `SignatureQueryBinder` (`TORP0082`). Gate:
   naming-policy parity tests against `System.Text.Json.JsonNamingPolicy.*`, golden generated
   code tests, incremental cache reuse tests, half-typed source resilience tests (no
   `CS8785`), and every diagnostic `TORP0210`–`TORP0218` + `TORP0082`.
4. **Live PostgreSQL 17/18 scenarios, Native AOT, and benchmarks:** run shared scenarios under
   JIT and Native AOT (zero IL/trimming warnings) on a plain `NpgsqlSlimDataSourceBuilder`
   (no `EnableDynamicJson`, no `EnableArrays()`): scalar comparisons and casts, missing vs
   JSON `null` vs SQL `NULL`, `22P02` error propagation, `Contains`/`ContainsJson`,
   `HasKey`/`HasAnyKey`/`HasAllKeys`, `string[]` elements, dictionaries, `OrderBy` + paging,
   tenant-scoped queries, `IStatelessSession.Query<T>()`, and `EXPLAIN` verification for every
   index in Decision 5. Gate: BenchmarkDotNet microbenchmark confirming 0 B descriptor
   navigation and comparing containment vs expression-indexed scalar queries.
5. **Docs:** update `docs/specification.md`, `docs/guide/mapping.md`,
   `docs/guide/diagnostics-reference.md` (with `DiagnosticsReferenceTests` passing), and
   `docs/adr/0027-jsonb-columns.md` cross-reference.

## Consequences and not built

**Consequences:**

- Zero breaking change to `ISqlDialect`, `IParameterBinder`, `ParameterSink`, `ICriteria<T>`,
  or existing `AsJsonb` storage mappings.
- Additive public types in `Torpor.Sql.Syntax` (`IJsonSqlDialect` and 7 nodes) and
  `Torpor.Sessions.Queries.Criteria` (JSON descriptor types).
- `MappingGenerator` gains document-graph analysis for `AsJsonb` columns, increasing work
  only for assemblies with `AsJsonb` mappings; equatable models keep incremental builds cached.
- Generated `<Entity>Columns` becomes a larger source contract when documents contain deeply
  nested types; renaming a serialized document property renames the corresponding descriptor
  (intentional compile-time safety).

**Not built in #106:**

- JSON projections (selecting a single JSON sub-field into a DTO without hydrating the row).
- Partial in-database updates (`jsonb_set`, `jsonb_strip_nulls`).
- SQL/JSON `jsonpath` predicates (`@?`, `@@`, `jsonb_path_query`).
- Array element predicate lambdas (`Tags.Any(...)`, object-array filtering).
- `jsonb_typeof` / explicit `IsJsonNull()` distinguishing JSON `null` from a missing key.
- Narrowing `[JsonDerivedType]` subclasses in typed path descriptors.
- `AsJson` (PostgreSQL `json` column type).
- Explicit `NULLS FIRST`/`LAST` and custom collation on JSON `OrderBy`.
- Signature-query (`[Aggregate]`) parameter binding directly into nested JSON paths.

## Open questions for the owner

1. **Nested descriptor severity for uninferable custom converters / static `JsonTypeInfo<T>`:**
   keep `TORP0210`, `TORP0211`, `TORP0212`, `TORP0216`, `TORP0217`, `TORP0218` at `Info` (never
   breaks existing `TreatWarningsAsErrors` builds), or make them `Warning`?
   *Recommended default:* **`Info`** (matching `TORP0097`).
2. **`?|` / `?&` parameter binding:** emit `ARRAY[$1, $2]::text[]` (works on a plain
   `NpgsqlSlimDataSourceBuilder` without `EnableArrays()`) or add `ParameterSink.AddArray<T>`
   and emit `$1::text[]` (one parameter regardless of key count, requires `EnableArrays()`)?
   *Recommended default:* **`ARRAY[$1, $2]::text[]`** so plain slim data sources stay plugin-
   and option-free.
3. **Max expansion depth for acyclic nested objects:** cap at `8` (default), or expose an
   optional `AsJsonb(metadata, maxPathDepth: ...)` DSL overload?
   *Recommended default:* fixed cap of **`8`** in Slice 3; add an overload only if a consumer
   hits it.
4. **Dictionary `Entry(string key)` / `HasKey(string key)` with `DictionaryKeyPolicy`:** accept
   the raw wire key as written, or apply `DictionaryKeyPolicy` automatically at runtime?
   *Recommended default:* **raw wire key** (no hidden string allocation or policy surprise).
5. **Opt-in toggle on `AsJsonb`?** Always generate nested path descriptors for every `AsJsonb`
   column with a `JsonSerializerContext`, or require opting in (e.g., `AsJsonb(...).Queryable()`)
   to avoid emitting large `<Entity>Columns` files for storage-only documents?
   *Recommended default:* **always generate** (zero ceremony, matches `Column<T, V>`), keeping
   the depth cap of `8` and cycle breaker to bound generated code size.
6. **`DateTime` cast (`::timestamptz` vs `::timestamp`):** cast `DateTime` to `::timestamptz`
   only (matching Npgsql's UTC convention), or omit `DateTime` from typed comparisons and
   encourage `DateTimeOffset`?
   *Recommended default:* **cast to `::timestamptz` for `DateTime`**, document that UTC is
   expected, and verify Npgsql 11 behavior in Slice 4 before freezing.
