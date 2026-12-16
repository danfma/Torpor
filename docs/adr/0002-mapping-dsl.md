# ADR-0002: Mapping DSL and its static-extraction rules

- **Status:** Accepted (2026-12-03; the owner chose "fields declared in the mapping")
- **Amended by** [ADR-0026](0026-composite-keys.md) (2026-12-11): a composite identifier is one value object, mapped with `ComponentAsId` (Decision 1 there); `Shape` names every key leaf, and a composite reference shares a key leaf's column, relaxing the duplicate-column rule for that case only.
- **Amended by [ADR-0027](0027-jsonb-columns.md) (2026-12-11):** column storage gains `AsJsonb(metadata)`,
  a JSON document in a `jsonb` column, on `Field` and `Property` members (TORP0120, TORP0121).
- **Risks addressed:** specification §7 risk 2
- **Evidence:**
  - `tests/Torpor.Generators.Tests`: generated code compiles, one test per diagnostic, incremental
    caching, reference-assembly visibility.
  - `tests/Torpor.Samples.Tests`: `samples/Ordering` hydrate, capture, dirty checking, `Verify()`
    and `VerifyAll()`. CI publishes this project as Native AOT and runs it (`aot-spikes` job), so
    the generated code and the null-instance probe are proven under AOT on every PR.

## Context

The specification requires mappings in the infrastructure, read at build time "without executing
code" (§8.3, risk 2), so that the generator can emit hydration, snapshots and dirty checking for
Native AOT. Phase 2 found that the generator **cannot see private members of the domain** (see
ADR-0003). This constrains what the DSL can refer to.

## Decision

A mapping is a class deriving from `Torpor.Mapping.ClassMapping<TEntity>`. The generator reads its
single parameterless constructor and **never executes it**: every DSL method throws
`NotSupportedException` if called.

```csharp
public sealed class OrderMapping : ClassMapping<Order>
{
    public OrderMapping()
    {
        Table("orders");
        Id<OrderId>("_id").ConvertedBy<OrderIdConverter, Guid>();
        Property(order => order.Number)                    // auto-property → <Number>k__BackingField
            .ConvertedBy<OrderNumberConverter, string>();
        Field<OrderStatus>("_status").ConvertedBy<OrderStatusConverter, string>();
        Field<string?>("_notes");
        Field<int>("_version").DeclaredOn<VersionedEntity>(); // field of a base class
        Component<Money>("_total", total =>
        {
            total.Property(money => money.Amount);
            total.Property(money => money.Currency).ConvertedBy<CurrencyCodeConverter, string>();
        });
    }
}
```

| DSL | Meaning | Checked at |
|---|---|---|
| `Schema(name)` | the schema of the table; optional, at most once (amended 2026-12-08, below) | build |
| `Table(name)` | table name: one identifier, never parsed | build |
| `Id<T>(field)` / `Field<T>(field)` | private field by **name and declared type** | startup (`Verify()`) |
| `Property(e => e.P)` | auto-property; writes `<P>k__BackingField` | build (property exists, is declared on the entity, its type is accessible) + startup (backing field) |
| `Component<T>(field, c => …)` | value-object struct implementing `IEquatable<T>`, flattened into columns (`c.Property`, `c.Field`) | build: each `c.Field`/`c.Property` must exist on the struct with that type (TORP0015), and every instance field of the struct must be mapped (TORP0016); struct fields survive in reference assemblies |
| `.Column(name)` | column name; default is snake_case of the member, with a run of capitals as one word (`_placedAt` → `placed_at`, `CustomerID` → `customer_id`, component `Total.Amount` → `total_amount`). This convention is a schema contract: changing it later breaks existing tables | build |
| `.ConvertedBy<TConverter, TProvider>()` | read through `IValueConverter<TField, TProvider>`; `TField` is the field type and must be non-nullable. Converters never receive NULL (ADR-0004, Decision 2); on a nullable field it is TORP0021 (and the compiler's CS8631 for `string?`, CS0311 for `Guid?`), which steers the user to the lifted form | build (generic constraint) |
| `.ConvertedBy<TConverter, TDomain, TProvider>()` on a nullable field (`NullableColumnConversion`, `Guid?`, `string?`) | lifted: `TDomain` is the field type without its nullability, read through `IValueConverter<TDomain, TProvider>`; the generated read is `IsDBNull ? default(T?) : FromProvider(...)`; the same setting as the instance form for TORP0013; also accepted on a non-nullable reference field, where the compiler flags only the receiver (CS8620) | build (generic constraint) |
| `.DeclaredOn<TBase>()` | the accessor names the base class that declares the field (ADR-0001) | build (`TBase` is a base class) + startup |

**Static-extraction rules** (build errors):

| Id | Rule |
|---|---|
| TORP0001 | Only DSL calls are allowed: no locals, conditionals, loops or other calls |
| TORP0002 | Names (schema, table, column, field) are string literals or constants |
| TORP0003 | A property selector is a direct member access of the lambda parameter |
| TORP0004 | `Table` and `Id` are called exactly once |
| TORP0005 | Exactly one parameterless instance constructor |
| TORP0006 | No duplicate column names |
| TORP0007 | The `DeclaredOn` type is a base class of the entity |
| TORP0008 | No two generated accessor names are equal ignoring letter case (they also become snapshot constructor parameters) |
| TORP0009 | A component is a struct implementing `IEquatable<T>` (dirty checking compares it whole) and maps at least one column |
| TORP0010 | The mapping class is not generic, not nested and not `partial` (a mapping is data in one constructor; a `partial` would let another part, possibly generated, add members or statements the reader treats as a different declaration) |
| TORP0011 | The mapping class name ends with `Mapping` and has a stem (`OrderMapping`), so generated names are unique per namespace |
| TORP0012 | No existing type in the mapping's namespace is named `<Stem>Persistence` or `<Stem>Snapshot` |
| TORP0013 | A setting (`Column`, `ConvertedBy`, `DeclaredOn`) appears at most once per chain |
| TORP0014 | The member name derived from a field (`_x` → `X`, `<P>k__BackingField` → `P`) is a valid identifier, not only underscores, and every full accessor name (including component `Member`+`Field` composites) avoids the names the generated code occupies (`GeneratedCodeNames`: `Accessors`, `Instantiate`, generated type names, `object` members) |
| TORP0015 | A component `Field`/`Property` exists on the struct with that type, and its nullability matches the real field unless either side is oblivious (annotations of private struct fields survive in reference assemblies) |
| TORP0016 | Every instance field of a component struct is mapped (otherwise hydration leaves it at default) |
| TORP0017 | Field, converter and provider types are accessible to the generated sibling class (not private/protected nested, not `file`) |
| TORP0018 | `Property(...)` targets a property declared on the entity itself; an inherited one gets the backing-field workaround in the message |
| TORP0019 | Names are not empty or whitespace (an empty table or column name would only fail when the generated shape is first used) |
| TORP0020 | A mapped column's reference type has known top-level nullability: not oblivious (`#nullable disable`, or declared in code compiled without nullable annotations). **Non-blocking**: see below |
| TORP0021 | The instance `ConvertedBy<TConverter, TProvider>()` is not used on a nullable field (`T?` value type, or reference type annotated `?`): converters never receive NULL, so such a field needs the lifted `ConvertedBy<TConverter, TDomain, TProvider>()`. Oblivious types are TORP0020's and are not reported twice |
| TORP0022 | The `Id<T>` type is non-nullable and implements `IEquatable<T>`, because it closes `IEntityPersistence<TEntity, TId, TSnapshot>` (`TId : notnull, IEquatable<TId>`) and keys the identity map (ADR-0004). An oblivious reference type is TORP0020's: it is read as non-nullable, since a key is never NULL. Enums do not implement `IEquatable<TEnum>`, so an enum identifier must be wrapped in a value object that implements `IEquatable<T>`; a converter does not help, because `TId` is always the field type and never the converter's provider type |
| TORP0023 | An entity is mapped at most once per assembly: `TorporMappings.AddTo` registers every mapping and a `MappingCatalog` holds one per entity, so a second mapping would make `AddTo` throw at run time. Reported on each mapping of that entity, from the registry stage where all mappings are collected. Each mapping still generates its own code; only the registry is affected: it keeps `VerifyAll()` and leaves `AddTo` out. Entities are compared by CLR identity (nullable annotations, tuple element names and `dynamic` are erased), so `Box<string>` and `Box<string?>` are one entity, as the catalog sees them at run time |
| TORP0024 | A scalar `Field`/`Property` of a struct type implements `IEquatable<T>`, because the generated `Changes` compares it with `EqualityComparer<T>.Default`, which boxes a struct without it (zero-boxing, ADR-0004). Enums (the comparer is specialised for them), primitives (they implement it) and `Nullable<T>` of a qualifying struct pass. Components are covered by TORP0009 |
| TORP0025 | A converter's provider type is not a `Nullable<T>`: converters never receive or return NULL (ADR-0004, Decision 2), and the binder never receives a `Nullable<T>` (ADR-0006, Decision 4). `notnull` on `TProvider` only warns (CS8714), and not at all in a nullable-disabled mapping. The field's nullability decides NULL |
| TORP0026 | No two mapped columns of one entity differ only in letter case (`status` and `Status`): query results are matched to columns ignoring case (ADR-0006, Decision 8), so both would claim the same result column. `EntityShape.Create` rejects the same at run time. Names that are identical are TORP0006's; a mapping with `x`, `x` and `X` reports both |
| TORP0044 | `Schema` is called at most once: a table belongs to one schema. An unreadable `Schema(...)` still counts as the call, so a mapping with two reports TORP0044 on the second whatever the first one was (amended 2026-12-08) |
| TORP0056 | A generated version (`Generated(VersionGeneration.Always)`) is a `uint`, `uint?`, or a struct (or nullable struct) converted to `uint` via `ConvertedBy`, on the column `xmin` (added 2026-12-08, [ADR-0016](0016-database-generated-version.md); amended 2026-12-16, [ADR-0030](0030-converted-versions.md)) |
| TORP0057 | A PostgreSQL system column (`xmin`, `xmax`, `cmin`, `cmax`, `ctid`, `tableoid`) is mapped only as a generated version, never as a column Torpor writes (added 2026-12-08, [ADR-0016](0016-database-generated-version.md)) |
| TORP0058 | The argument of `Generated` is a compile-time constant of `VersionGeneration` with a defined value (added 2026-12-08, [ADR-0016](0016-database-generated-version.md)) |
| TORP0059 | The argument of `OneToMany(...).BatchSize` is a compile-time constant `int` of at least 1 (added 2026-12-08, [ADR-0017](0017-fetch-strategies.md)) |

TORP0020 is the only non-blocking rule of a mapping. Every other per-mapping diagnostic rejects the
mapping it belongs to and nothing is generated. TORP0023 is different: it belongs to the registry
stage, where all mappings are collected, so it rejects no mapping, only the registry's `AddTo`.
TORP0020 is reported (an error by default) but the mapping still
generates, so a user who lowers its severity in `.editorconfig`
(`dotnet_diagnostic.TORP0020.severity = none`) or suppresses it with
`#pragma warning disable TORP0020` gets code with the read-as-null fallback. A rule is non-blocking
through the `NonBlocking` custom tag on its descriptor, and only blocking diagnostics reject a mapping.

Errors do not cascade: an invalid `Table(...)` reports TORP0002 only, and a component lambda with
an error skips TORP0009/TORP0016. DSL arguments are matched by parameter, so named arguments and
`(x) => x.P` lambdas work. Class-level diagnostics point at the class identifier.

Diagnostics store a file path and a span instead of a `SyntaxTree`, so the pipeline model stays
cacheable. When the diagnostic is reported, the location is rebuilt on the compilation's own tree
(found by a unique, non-empty path, with the span inside it); the external-file location
(`Location.Create(path, span, lineSpan)`) is only the fallback, and pragmas cannot reach it.

**Amendment: schema-qualified tables (2026-12-08, first-user requirement).** A modular monolith
with one PostgreSQL schema per module maps tables of the same name in different schemas, which one
quoted identifier cannot say.

```csharp
public sealed class EnrollmentMapping : ClassMapping<Enrollment>
{
    public EnrollmentMapping()
    {
        Schema("academic");      // NHibernate's mapping-by-code name; optional
        Table("enrollments");
        Id<Guid>("_id");
    }
}
```

- `Schema(name)` is optional and independent of `Table(name)`, in either order. Without it nothing
  changes: the table is written unqualified and the connection's `search_path` finds it.
- **`Table("a.b")` stays one identifier.** Neither name is ever parsed: a dot is a legal character
  of a quoted PostgreSQL identifier, so `Table("people.students")` is the table `"people.students"`,
  as before this amendment. Splitting on the dot would break such a table, and would need its own
  escaping rules for a name that really holds one. The schema has its own call instead.
- The generator emits both parts into the shape as a `Torpor.Sql.TableName` value object (schema
  optional, table required), which replaces the `string` table of `EntityShape` and of every
  statement node (ADR-0006, Decision 1, amended the same day). A dialect quotes each part on its
  own: `"academic"."enrollments"`. Every statement Torpor generates for the entity is qualified:
  get by id, criteria, lazy many-to-one loads, collection selects, tenant-filtered and versioned
  writes. Native SQL is the user's own text, schema included.
- Diagnostics: a schema is a name, so a non-constant one is TORP0002 and an empty or whitespace one
  is TORP0019, the rules `Table` and `Column` already use, reported at the `Schema(...)` call; no
  rule was duplicated for them. A second `Schema(...)` is the new TORP0044.
- The messages of generated code name the table as `schema.table` (unquoted), so two tables of one
  name can be told apart.
- Not decided here: a default schema for a whole assembly or session factory (NHibernate's
  `default_schema`), and a schema chosen per tenant at run time (ADR-0013's routing slice).
- With the schema-per-tenant routing of ADR-0013 (merged before this amendment), a table
  qualified with `Schema(...)` bypasses the `search_path` the route sets: every tenant reads and
  writes that one schema. This is Hibernate's behaviour for an explicitly qualified table under
  its schema strategy, and the way to map a table shared by all tenants; for a per-tenant table it
  breaks isolation silently. Nothing refuses it today: a route is a data source the application
  builds, and the session factory cannot tell it is schema-routed. Open for the owner: refuse a
  qualified shape under schema routing, or keep it as the shared-table mechanism and pin it with a
  scenario.

A `DiagnosticAnalyzer` reporting these rules is the canonical future evolution: it would bring
native pragma and `.editorconfig` handling and keep the work out of the generator pipeline.

**Startup verification.** For each mapping the generator emits `<Stem>Persistence.Verify()`, where
`<Stem>` is the mapping class name without the `Mapping` suffix (`OrderMapping` →
`OrderPersistence`), so two mappings of the same entity do not collide. Field accessors are called
with a null instance (struct accessors with a default value):

- `MissingMemberException` (`MissingFieldException`): the name, type or declaring type is wrong;
  reported as `field _x (T) not found`.
- `NullReferenceException`: the accessor resolved, so the member exists.
- any other exception: reported as `failed: <Type>: <message>`.

The constructor probe really runs the private parameterless constructor, so **any** exception
there is a problem, `NullReferenceException` included.

The generator also emits one registry per compilation, `<AssemblyName>.TorporMappings.VerifyAll()`
(internal), which runs every `Verify()` and throws an `AggregateException` of the
`MappingMismatchException`s. A single test calling it covers all mappings in CI.

The behaviour is the same under JIT and Native AOT (verified on 2026-12-03). `Verify()` throws
`MappingMismatchException` with one message per mismatched member. The session factory will call it
at startup (Phase 3). The constructor probe calls the private parameterless constructor, which must
therefore have no side effects.

## Amendment: diagnostics on mapped fields (2026-12-10, revised 2026-12-11)

### Context

ADR-0001 promised a suppressor for fields that hydration writes through `UnsafeAccessor`.
C# does not count those writes, or the generated reads, as assignments or uses of the domain
field. Warnings as errors therefore reject a valid domain. IDE0044 also suggests `readonly` on a
field that hydration writes after construction. Since ADR-0022 no lazy struct caches state, so
`readonly` no longer breaks anything; it misstates how the field is used.

### Decisions

Ship `MappedFieldSuppressor` in `Torpor.Generators`, the analyzer assembly of the `Torpor` package
that carries the mapping generator (specification §6). Suppress a diagnostic only when it is
located on the declarator of an instance field that an accepted `ClassMapping<TEntity>` of the
same compilation maps.

`MappingReader` decides which fields those are, in a field-use read (`ReadPurpose.FieldUse`): the
generator's read of the same mapping, run after generation, which records the field symbols it
resolves. Its one difference is TORP0012: the generator's own types exist by then, so a type counts
as a conflict only when it is declared outside the generator's output, which the driver places at
`<base>/Torpor.Generators/Torpor.Generators.MappingGenerator/<hint name>`. The reads of all the
compilation's mappings are then resolved against each other exactly as the pipeline resolves them
(ADR-0008, Decision 1): a reference to an unmapped target (TORP0028) or to a rejected one
(silently), a missing reference type (TORP0068), a refused one (TORP0069 at its declaration) or
one that cannot be closed (TORP0070), a cycle, and every other refusal of that step leave the
mapping without generated code, so its fields count for nothing. The forms and their fields:

- `Field`, `Id`, `Version` and `TenantId` by name: the field on the entity, or on the base that
  `DeclaredOn<TBase>` names. `Property` and the property forms: the auto-property's backing field,
  never a hand-written field.
- `Component` and `ComponentAsId`: the entity's field and the struct field of every column.
- `ManyToOne`: with `KeyOnly`, a field of the key type, nullable when the target is; otherwise a
  field of the assembly's reference type over the target and the key (ADR-0022), and only when
  the generator accepts that reference type.
- `OneToMany`: an `IList<TChild>` field.
- Column modifiers (`Column`, `Columns`, `ConvertedBy`, enum storage, `AsJsonb`) do not change
  which field is used.

The field must have the type the generated accessor declares, nullable annotations aside.
Unmapped and static fields, other types, unresolved or half-typed calls and every mapping the
generator refuses (a blocking diagnostic of the reader or of the resolution, or a class its
syntactic filter does not read, such as a base not named `…ClassMapping`) suppress nothing. One
limit: the suppressor reads every tree of the compilation, so a mapping declared in another source
generator's output, which Torpor's generator never sees, would count; no known generator emits one.

| Suppression id | Diagnostic | Justification message |
|---|---|---|
| TORPS0001 | CS0649 | Torpor hydration assigns this mapped field through a generated accessor. |
| TORPS0002 | CS0169 | Torpor persistence uses this mapped field through a generated accessor. |
| TORPS0003 | IDE0044 | Torpor hydration writes this mapped field after construction through a generated accessor. |
| TORPS0004 | IDE0051 | Torpor persistence uses this mapped field through a generated accessor. |
| TORPS0005 | IDE0052 | Torpor persistence reads this mapped field through a generated accessor. |
| TORPS0006 | CS0414 | Torpor persistence reads this mapped field through a generated accessor. |

The suppressor does nothing until a supported diagnostic sits on an instance field's name, and a
compilation that does not reference `ClassMapping<TEntity>` stops there. In a build that trigger
depends on the code; in the IDE it is almost always met, since IDE0044 is reported (at Info) on
any private field that is never written. In practice the cost is therefore one full,
non-incremental read and resolution of the compilation's mappings per compilation version: the
candidates are the top-level classes the mapping pipeline's own syntactic filter accepts, no member
body is entered, and the result is cached per compilation (a cancelled read caches nothing).

Roslyn suppressors see one compilation. They cannot change diagnostics from an already-built
referenced project, or inspect a future project that references the current one. Installing the
mapping package in Infrastructure cannot suppress Core's warnings. Even installing the analyzer
alone in Core cannot prove a mapping that lives only in Infrastructure. This narrows ADR-0001's
promise: automatic suppression requires domain source and mappings in the same compilation,
with the mapping package's analyzer enabled there. Separate namespaces are sufficient.

A persistence-ignorant Core with mappings in Infrastructure remains supported. In that layout,
initialize ORM-written fields explicitly or use narrowly scoped compiler pragmas and editor
configuration in Core. Do not add a reverse project reference. There is no cross-project
automatic suppression or generated manifest in this amendment. Roslyn can suppress warnings
promoted by `TreatWarningsAsErrors` or by a severity setting; diagnostics that are errors by
nature are not suppressible. Disabled suppression descriptors remain under the user's control.

### Deviations from NHibernate

NHibernate's runtime mappings cannot establish field use to the compiler. Torpor's local static
mappings can. Neither changes diagnostics already emitted by another project.

### Consequences and implementation slice

The suppressor adds no runtime reflection or AOT code. It does not infer mappings from field
naming conventions. `tests/Torpor.Generators.Tests` (`MappedFieldSuppressorTests`) runs the
generator, then the suppressor with the IDE's real code-style analyzers
(`Microsoft.CodeAnalysis.CSharp.CodeStyle` at the generator's Roslyn version), every field-use
diagnostic enforced as an error: mapped and unmapped fields; each supported diagnostic, with the
fields declared apart and in one declaration; every DSL form above; declaring-type and type
mismatches; refused, nested and half-typed mappings, mappings refused at resolution (TORP0028, a
rejected target, TORP0068) and for a type conflict (TORP0012); and the two-project layout
(Core with the analyzer and no mapping keeps its errors; the mapping in Infrastructure suppresses
nothing). The real analyzers report every one of these diagnostics on
the field's identifier, also in a declaration of several fields. An SDK build of a consumer with
`EnforceCodeStyleInBuild` was not run; it loads the SDK's own copy of the same analyzers.

### Open questions

1. Should a domain-side mapping manifest enable suppression in a separate Core build? Recommend
   waiting for a concrete need. The default is the local-compilation rule above.
2. Should a suppressor scoped to fields of the reference type (ADR-0022) complement this one? It
   would recognise such a field by its type alone, so it could run in Core's own build where no
   mapping is visible, but only for references: scalar, component and collection fields would keep
   their diagnostics, and a field of that type that no mapping uses would be silenced too.
   Recommend not now: the same-compilation rule covers every member kind and never guesses.

## Generated code (per mapping, in the mapping's namespace)

The runtime contract of this code is decided in ADR-0004 (Decision 4); this is its shape.

- `<Stem>Snapshot`: an `internal readonly struct` with one property per mapped member. A
  component is stored whole, and compared with its own equality.
- `<Stem>Persistence`: an `internal sealed class` with a private constructor that implements
  `IEntityPersistence<TEntity, TId, <Stem>Snapshot>` **explicitly**, so none of its members is on
  the type's own surface; callers (the session, the registry, tests) go through a type parameter
  constrained to the interface. `TId` is the field type of `Id<T>` (TORP0022). Its members:
  - `Shape`, a cached `EntityShape`: the table, the columns in ordinal order and the identifier as
    the only key column (no composite keys; ADR-0026 adds `ComponentAsId`, whose leaves are all key columns);
  - `Hydrate(DbDataReader)`; *(since ADR-0006, 2026-12-05: `ReadId<TColumns>(reader, columns)` and `Hydrate<TColumns>(reader, columns, id)`, with `TColumns : struct, IColumnMap`, Decision 8;
    every column is read through the column map)*
  - `Capture(entity)`;
  - `IdOf(entity)`;
  - `Changes(entity, in snapshot)`, a `ColumnSet` of the changed columns. It compares every member
    except the id with `EqualityComparer<T>.Default` and does not box. Granularity is the member:
    a changed component sets all its columns. "Dirty" is `!Changes(...).IsEmpty`;
  - `BindId(id, sink)`, `BindInsert(entity, sink)` (every column, in ordinal order) and
    `BindUpdate(entity, changes, sink)` (the changed columns in ascending ordinal order, then the
    key; the order `ISqlDialect.Update` numbers its placeholders, `EntityStatementSyntax.Update`
    since ADR-0006, 2026-12-04). The key is never an updatable
    column: `BindUpdate` throws `ArgumentOutOfRangeException` for its ordinal;
  - `Verify()`;
  - private `FromProvider`/`ToProvider` helpers, which call converters through the interface
    constraint (a converter may implement its members explicitly), and private
    `[UnsafeAccessor]` declarations.
- `<AssemblyName>.TorporMappings` (internal): `AddTo(MappingCatalog)` registers every mapping
  (`catalog.Add<OrderPersistence, Order, OrderId, OrderSnapshot>()`), and `VerifyAll()` runs every
  `Verify()` through the contract.
- `Hydrate` reads by ordinal. Columns whose provider type (the converter's provider type, or the
  field's underlying type) has an abstract `DbDataReader` getter use it: `bool`, `byte`, `short`,
  `int`, `long`, `float`, `double`, `decimal`, `char`, `string`, `Guid`, `DateTime`. Every other
  type (`DateTimeOffset`, enums, ...) uses `GetFieldValue<T>`. `GetValue` is never called. The
  converter's `FromProvider` applies on top.
- Binding writes each value through `ToProvider` into `ParameterSink.Add<TProvider>`, generic all
  the way down, so nothing boxes before the driver's binder. A NULL of a nullable field is
  `AddNull<TProvider>()`, typed with the provider type; the value is unwrapped with a pattern before
  the converter, so a converter never sees NULL on writes either. A non-nullable reference field
  that holds null at run time throws `InvalidOperationException` naming the column and the field,
  like hydration does.
- NULL handling on reads follows the declared field type, because `Verify()` cannot see reference
  nullability (`string` and `string?` are one runtime type):
  - `T?` value types and annotated reference types (`string?`) read NULL as null;
  - oblivious reference types (declared without nullable annotations) are a TORP0020 error by
    default; only when the user opts out of that rule is NULL read as null (`ReadAsNull`, and the
    field is generated as `string?`). An oblivious identifier is the exception: it is read as
    non-nullable;
  - non-annotated reference types (`string`) throw `InvalidOperationException` naming the column
    and the field, instead of an obscure provider cast error;
  - non-nullable value types do no `IsDBNull` check (hot path), so NULL fails with the provider's
    own exception. This asymmetry is deliberate until benchmarks say the check is free.

  Where the nullability comes from: `Field<T>`/`Id<T>` use the `T` written in the mapping, which
  nothing can compare with the private class field (stripped from the reference assembly).
  `Field<string>` over a real `string? _x` throws on the first NULL; `Field<string?>` over
  `string _x` lets NULL into a non-nullable field. `Property(...)` uses the entity's declaration.
  Component columns are compared with the real struct field (TORP0015, skipped when either side
  is oblivious) and hydrated with the real field's type, so an oblivious mapping cannot let NULL
  into a non-nullable struct field; only an oblivious real field falls back to the mapping's type.
  TORP0020 is reported at the DSL call whenever the type finally used is oblivious: a
  `Field<T>`/`Id<T>` argument written in a `#nullable disable` mapping, a `Property(...)` of an
  entity compiled without nullable annotations, or a component column whose effective type is
  oblivious. Only the top-level annotation is compared (`List<string?>`
  vs `List<string>` is not reported).

  A converter is never called for NULL, on reads or writes (ADR-0004, Decision 2).
  NULL value columns use an explicit `default(T?)`. A bare `default` took the type of the other branch: a test caught a NULL
  `DateTimeOffset?` being read as `0001-01-01`.

## Consequences

- A misspelled private field compiles and fails at startup or in CI, not in the editor. This is
  the cost of option A. The alternatives were a domain-side manifest generated by `Torpor.Domain`
  (needs a marker and adds public types to every domain) and mappings inside the domain (violates
  §2).
- Writes (`INSERT`/`UPDATE` parameters, `ToProvider`) and the dirty-column mask are generated
  (ADR-0004, Decisions 3 and 4); no SQL is executed until the session arrives (Phase 3, Slice 3).
- Lazy references and collections are not mapped yet (out of scope). The DSL must not assume
  synchronous loading (§7 risk 13).
- Open: properties with a hand-written setter and no auto-property backing field must be mapped
  with `Field<T>`. `Verify()` reports the missing `<P>k__BackingField` otherwise.
- Components must map every instance field (TORP0016). There is no `Ignore`/transient setting;
  a value object with cached or derived state is not supported until a real case asks for it.
- Default column names treat acronyms as words (`UserIDs` → `user_ids`, `IPv4` → `ipv4`,
  `OAuth` → `o_auth`); known ambiguity: `IDIs` → `idis`. Use `.Column(...)` for such names.
- A mapping must derive **directly** from `ClassMapping<T>` (no intermediate base mapping).
- An auto-property **inherited** from a base class cannot use `Property(...)` (TORP0018). Map
  `Field<T>("<P>k__BackingField").DeclaredOn<TBase>()` instead; the member is named `P`.
- The syntax predicate looks for a base type whose name ends with `ClassMapping`. A mapping
  that derives through a `using` alias with another name is not seen.
- Open: generated hint names are not normalised for case (two mappings in namespaces that differ
  only by case are an unhandled edge).
- Open: `Component(...)` has no `DeclaredOn`; a component field declared in a base class is not
  supported yet.
- Decided in ADR-0004: the session factory finds generated code through `TorporMappings.AddTo`
  and drives it through the static abstract members of `IEntityPersistence`, implemented
  explicitly.
- An assembly maps each entity at most once (TORP0023), because `AddTo` registers every mapping and
  a catalog holds one per entity. Two mappings of one entity (for example, two table layouts) need
  two assemblies until a way to pick mappings is decided.
- Open: the per-compilation registry `<AssemblyName>.TorporMappings` is not covered by TORP0012;
  a user type with that name (or a type named like the derived namespace) fails as a compiler error
  inside the generated file.
- Decided in ADR-0004: `IValueConverter` moved from `Torpor.Mapping.Conversion` to `Torpor.Conversion` (with `notnull` constraints), because queries (spec §5.2/§5.4) use it outside mappings. It was a prerelease break.
- The pack smoke test (consumer project restoring the local nupkg and running `Verify()`) is
  manual, recorded in the plan; it is not in CI yet.
