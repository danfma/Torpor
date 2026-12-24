# Diagnostics reference

Every build diagnostic Torpor's generator reports, by id. The ids, titles and severities are those
of `src/Torpor.Generators/AnalyzerReleases.Unshipped.md` and the descriptors in
`MappingDiagnostics`, `ProjectionDiagnostics` and `ContextDiagnostics`; a test
(`tests/Torpor.Generators.Tests/Docs/DiagnosticsReferenceTests.cs`) fails when an id is missing here,
listed twice, or differs from its descriptor in title, message, severity or category, and when
the [suppressions](#suppressions) table differs from the suppressor's own.

Each entry gives the severity, the category, the message (`{0}`, `{1}`... are filled in), the
cause, the fix and the ADR with the rationale. An error leaves that mapping, or that query, without
its generated code (a refused repository query gets a body that throws), and the rest of the
assembly still generates. Ids are never reused: TORP0030 and TORP0032 were retired with `LazyRef`
([ADR-0022](../adr/0022-explicit-reference-state.md)). Some gaps are held for designed work:
TORP0027 is reserved for the typed-accessor safety net ([ADR-0008](../adr/0008-many-to-one.md),
Decision 7).
TORP0060 stays unallocated ([ADR-0017](../adr/0017-fetch-strategies.md)), and the other gaps
were never allocated.

To find one, search this page for its id.

- [Mappings](#mappings) (`Torpor.Mapping`)
- [Projections](#projections) (`Torpor.Projections`)
- [Session contexts and repositories](#session-contexts-and-repositories) (`Torpor.Context`)
- [Runtime errors of read-only entities](#runtime-errors-of-read-only-entities)
- [Runtime errors of stateless sessions](#runtime-errors-of-stateless-sessions)
- [Suppressions](#suppressions)

## Mappings

Reported on a `ClassMapping<T>` and its DSL calls, or on `[assembly: ReferenceType(...)]`.

### TORP0001: Unsupported mapping statement

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Mappings are read at build time and may only call the mapping DSL: {0}`

**Cause.** The mapping constructor contains a statement other than a call of the mapping DSL (a loop, a local, a call of your own helper). The generator reads mappings from syntax and never runs them.

**Fix.** Write only DSL calls (`Table`, `Id`, `Field`, `Property`, ...) in the constructor, each as a plain statement.

### TORP0002: Mapping name must be a constant

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `'{0}' must be a string literal or constant`

**Cause.** A name passed to the DSL (a table, a field, a column) is computed, not a constant.

**Fix.** Pass a string literal, a `const` or `nameof(...)`.

### TORP0003: Unsupported property selector

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `A property selector must be a direct member access such as 'x => x.Name'`

**Cause.** A `Property(...)` selector is not a direct member access: a method call, a chain or a cast.

**Fix.** Use `x => x.Member`. For a member of a base class, map its backing field (TORP0018).

### TORP0004: Incomplete mapping

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md), [ADR-0026](../adr/0026-composite-keys.md).

> `The mapping of {0} must call {1} exactly once`

**Cause.** `Table` or the identifier (`Id` or `ComponentAsId`) is missing, or called more than once.

**Fix.** Call it exactly once in the mapping.

### TORP0005: Unsupported mapping constructor

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `A mapping must declare exactly one parameterless instance constructor`

**Cause.** The mapping class has no parameterless constructor, or more than one constructor.

**Fix.** Declare exactly one parameterless instance constructor and put the DSL calls in it.

### TORP0006: Duplicate column

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md), [ADR-0026](../adr/0026-composite-keys.md).

> `Column '{0}' is mapped more than once`

**Cause.** Two members map the same column name, after the defaults are applied (snake_case of the member name).

**Fix.** Give one of them another name with `.Column("...")`. Columns shared by a composite key follow TORP0114 to TORP0117.

### TORP0007: DeclaredOn type is not a base class

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `'{0}' is not a base class of '{1}'`

**Cause.** `DeclaredOn<T>()` names a type that is not a base class of the entity.

**Fix.** Name the class that declares the field, from the entity's base classes.

### TORP0008: Duplicate member name

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Members {0} map to the same generated name (names are compared ignoring letter case)`

**Cause.** Two members produce the same generated name (generated names ignore letter case), so the generated accessors would collide.

**Fix.** Rename one field, or map it under another member name.

### TORP0009: Invalid component

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Component '{0}' must be a struct that implements IEquatable<{0}> and maps at least one column`

**Cause.** A `Component<T>` (or `ComponentAsId<T>`) type is not a struct implementing `IEquatable<T>`, or maps no column.

**Fix.** Make the value object a `readonly record struct` (records implement `IEquatable<T>`) and map at least one member.

### TORP0010: Unsupported mapping class

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `A mapping must be a non-generic, non-nested and non-partial class`

**Cause.** The mapping class is generic, nested or `partial`.

**Fix.** Declare it as a top-level, non-generic, non-partial class: `public sealed class OrderMapping : ClassMapping<Order>`.

### TORP0011: Invalid mapping name

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Mapping '{0}' must be named after its entity with the 'Mapping' suffix, such as 'OrderMapping'`

**Cause.** The mapping class is not named after its entity with the `Mapping` suffix.

**Fix.** Rename it `<Entity>Mapping`; the generated types are named from that stem.

### TORP0012: Generated type conflicts with an existing type

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Namespace '{0}' already declares '{1}', which mapping '{2}' generates`

**Cause.** The mapping's namespace already declares a type the generator emits (`<Entity>Persistence`, `<Entity>Snapshot`, `<Entity>Columns`, and `<Entity>Associations` for an entity with an association). A subclass of a hierarchy emits `<Entity>Columns`, and `<Entity>Associations` when it declares or inherits an association.

**Fix.** Rename or move your type, or move the mapping to another namespace.

### TORP0013: Repeated mapping setting

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `'{0}' is set more than once on the same member; only one is allowed`

**Cause.** A setting (`Column`, `ConvertedBy`, `DeclaredOn`, ...) is called twice on the same member.

**Fix.** Keep one call.

### TORP0014: Invalid member name

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Member name '{0}', derived from '{1}', is not a valid C# identifier or is reserved by the generated code`

**Cause.** The member name derived from a field (`_total` gives `Total`) is not a valid C# identifier, or a name the generated code reserves.

**Fix.** Rename the field.

### TORP0015: Component field mismatch

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Component '{0}' has no instance field {1} of type '{2}'{3}`

**Cause.** A component maps a field that the component type does not declare, or declares with another type.

**Fix.** Name an instance field of the component with its exact type.

### TORP0016: Unmapped component field

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md), [ADR-0026](../adr/0026-composite-keys.md).

> `Component '{0}' does not map {1}, which hydration would leave at its default value`

**Cause.** A component field is not mapped, so hydration would leave it at its default value.

**Fix.** Map every instance field of the component (or of the composite key).

### TORP0017: Type is not accessible to the generated code

Error, `Torpor.Mapping`. See [ADR-0001](../adr/0001-aot-member-access.md).

> `Type '{0}' is not accessible to the generated persistence code; declare it internal or public, outside private, protected and file types`

**Cause.** A type the generated code must name (the entity, a value object, a converter) is `private`, `protected` or `file`.

**Fix.** Declare it `internal` or `public`.

### TORP0018: Inherited property

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Property '{0}' is declared on base class '{1}'; map its backing field instead: Field<{2}>("<{0}>k__BackingField").DeclaredOn<{1}>()`

**Cause.** `Property(...)` selects a property declared on a base class.

**Fix.** Map its backing field instead: `Field<T>("<Name>k__BackingField").DeclaredOn<Base>()`.

### TORP0019: Mapping name is empty or whitespace

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `Name passed to '{0}' must not be empty or whitespace`

**Cause.** A name passed to the DSL is empty or white space.

**Fix.** Pass a non-empty name.

### TORP0020: Nullability is unknown

Error, `Torpor.Mapping`. See [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `Nullability of {0} is unknown because nullable annotations are disabled; enable nullable reference types (#nullable enable) where it is declared`

**Cause.** A mapped member is declared where nullable reference types are disabled, so Torpor cannot tell whether NULL is allowed. It is an error by default, but it does not block generation: you may lower its severity, and NULL is then read as `null`.

**Fix.** Enable nullable reference types (`<Nullable>enable</Nullable>` or `#nullable enable`) where the member is declared.

### TORP0021: Nullable field needs the lifted converter

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md), [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `'{0}' is nullable; use the lifted ConvertedBy<TConverter, {1}, TProvider>() so the converter never receives NULL`

**Cause.** A nullable field uses the converter form for non-nullable fields. Converters never receive NULL.

**Fix.** Use the lifted form, `ConvertedBy<TConverter, TDomain, TProvider>()`, which handles NULL around the converter.

### TORP0022: Unsupported identifier type

Error, `Torpor.Mapping`. See [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `Identifier type '{0}' must be non-nullable and implement IEquatable<{0}>, because sessions key their identity map on it`

**Cause.** The identifier type is nullable or does not implement `IEquatable<T>`. Sessions key their identity map on it.

**Fix.** Use a non-nullable type that implements `IEquatable<T>`, such as `Guid` or a `readonly record struct`.

### TORP0023: Entity mapped more than once

Error, `Torpor.Mapping`. See [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `Entity '{0}' is mapped more than once in this assembly ({1}); a catalog holds one mapping per entity`

**Cause.** The assembly holds two mappings of one entity.

**Fix.** Keep one mapping per entity in the assembly.

### TORP0024: Field type would be boxed by dirty checking

Error, `Torpor.Mapping`. See [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `Field type '{0}' is a struct that does not implement IEquatable<{0}>; dirty checking would box it`

**Cause.** A field's type is a struct that does not implement `IEquatable<T>`, so dirty checking would box it to compare.

**Fix.** Implement `IEquatable<T>` (a `record struct` does), or map it through a converter.

### TORP0025: Converter provider type is nullable

Error, `Torpor.Mapping`. See [ADR-0004](../adr/0004-dialect-binding-and-runtime-contract.md).

> `Converter '{0}' declares the provider type '{1}', a Nullable<T>; converters never receive or return NULL, so declare '{2}' and let the field's nullability decide NULL`

**Cause.** A converter declares `Nullable<T>` as its provider type.

**Fix.** Declare the non-nullable provider type; the field's own nullability decides NULL.

### TORP0026: Columns differ only in letter case

Error, `Torpor.Mapping`. See [ADR-0006](../adr/0006-query-runtime-contract.md).

> `Columns {0} differ only in letter case; query results are matched ignoring case, so Torpor could not tell them apart. Give them names that differ in more than case.`

**Cause.** Two columns differ only in letter case. Query results are matched to columns ignoring case.

**Fix.** Give them names that differ in more than case.

### TORP0028: The ManyToOne target is not mapped in this compilation

Error, `Torpor.Mapping`. See [ADR-0008](../adr/0008-many-to-one.md).

> `The target '{1}' of the reference '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)`

**Cause.** The target of a `ManyToOne` has no mapping in this compilation, or is an abstract subclass of a table-per-hierarchy mapping with no concrete type below it (`TORP0168`). Mappings in another assembly cannot be read yet.

**Fix.** Map the target in the same assembly. For an abstract subclass with no rows, map a concrete subclass below it.

### TORP0029: The ManyToOne identifier type is not the target's

Error, `Torpor.Mapping`. See [ADR-0008](../adr/0008-many-to-one.md).

> `The reference '{0}' declares the identifier type '{2}', but '{1}' is identified by '{3}'`

**Cause.** The `TId` of `ManyToOne<TTarget, TId>` is not the identifier type of the target's mapping.

**Fix.** Use the target's identifier type.

### TORP0031: Self-reference or cycle of ManyToOne references

Error, `Torpor.Mapping`. See [ADR-0008](../adr/0008-many-to-one.md), [ADR-0019](../adr/0019-unidirectional-one-to-many.md).

> `The {0} of '{1}' to '{2}' closes a cycle of many-to-one references and key-owning collections (a self-reference is one); a flush rank cannot order it. Map the key of a reference as a plain field instead.`

**Cause.** A many-to-one reference (or a key-owning collection) closes a cycle, a self-reference included. A flush orders writes by type, so it cannot order a cycle.

**Fix.** Map the key of one reference as a plain field (`Field<Guid?>("_parentId")`, as `tests/Torpor.Npgsql.Scenarios/Trees/OrgUnitMapping.cs` does) and write it yourself. A `.KeyOnly()` member is still an association and still closes the cycle.

### TORP0033: The OneToMany child is not mapped in this compilation

Error, `Torpor.Mapping`. See [ADR-0009](../adr/0009-one-to-many.md).

> `The child '{1}' of the collection '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)`

**Cause.** The child of a `OneToMany` has no mapping in this compilation, or is an abstract subclass of a table-per-hierarchy mapping with no concrete type below it (`TORP0168`).

**Fix.** Map the child in the same assembly. For an abstract subclass with no rows, map a concrete subclass below it.

### TORP0034: OneToMany has no Inverse

Error, `Torpor.Mapping`. See [ADR-0009](../adr/0009-one-to-many.md), [ADR-0019](../adr/0019-unidirectional-one-to-many.md).

> `The collection '{0}' must declare who owns the key: .Key("column") (the collection owns the key) or .Inverse("childField") (the child's reference owns it)`

**Cause.** A `OneToMany` does not say who owns the foreign key.

**Fix.** Add `.Inverse("childField")` (the child's `ManyToOne` owns it) or `.Key("column")` (the collection owns it).

### TORP0035: The OneToMany Inverse is not a ManyToOne of the child back to this entity

Error, `Torpor.Mapping`. See [ADR-0009](../adr/0009-one-to-many.md).

> `The collection '{0}' names '{1}' as its inverse, but '{2}' has no ManyToOne field '{1}' that points to '{3}'`

**Cause.** `.Inverse("...")` names a field that is not a `ManyToOne` of the child pointing back to this entity.

**Fix.** Name the child's `ManyToOne` field that references the owner.

### TORP0036: The OneToMany Cascade is not a constant of Cascade

Error, `Torpor.Mapping`. See [ADR-0009](../adr/0009-one-to-many.md).

> `The cascade of the collection '{0}' must be a compile-time constant of Cascade with defined flags (None, Persist, Remove, DeleteOrphans, All)`

**Cause.** The argument of `.Cascade(...)` is not a compile-time constant of `Cascade` with defined flags.

**Fix.** Pass constant flags: `Cascade.All | Cascade.DeleteOrphans`, `Cascade.Persist`, and so on.

### TORP0037: Two collections name the same child back-reference

Error, `Torpor.Mapping`. See [ADR-0009](../adr/0009-one-to-many.md).

> `The collections {0} name the same back-reference '{1}' of '{2}'; they would load the same rows`

**Cause.** Two collections of the same owner name the same back-reference of the child; they would load the same rows. In a table-per-hierarchy mapping this includes collections declared on different types of the hierarchy, when one member type includes the other.

**Fix.** Give each collection its own `ManyToOne` on the child, or keep one collection.

### TORP0038: Invalid counter version

Error, `Torpor.Mapping`. See [ADR-0010](../adr/0010-optimistic-concurrency.md), [ADR-0016](../adr/0016-database-generated-version.md), [ADR-0030](../adr/0030-converted-versions.md).

> `The version '{0}' is a '{1}'; a counter version is an int or a long, nullable or not, or a struct converted to one of them (ConvertedBy), because the session increments it; for PostgreSQL's xmin, use Version<uint>(…).Column("xmin").Generated(VersionGeneration.Always)`

**Cause.** A counter version is not an `int`, `long`, `int?`, `long?`, or a struct (nullable or not) converted to `int` or `long`. The session increments it.

**Fix.** Use `Version<int>`, `Version<long>`, their nullable forms, or a struct converted to `int` or `long`. For PostgreSQL's `xmin`, use `Version<uint>(...).Column("xmin").Generated(VersionGeneration.Always)`.

### TORP0039: More than one Version

Error, `Torpor.Mapping`. See [ADR-0010](../adr/0010-optimistic-concurrency.md).

> `An entity has at most one Version; '{0}' is the second`

**Cause.** The mapping declares a second `Version`.

**Fix.** Keep one version per entity.

### TORP0040: Generated column member conflicts

Error, `Torpor.Mapping`. See [ADR-0011](../adr/0011-criteria-queries.md), [ADR-0026](../adr/0026-composite-keys.md).

> `Generated column member '{0}' for '{1}' conflicts with {2}`

**Cause.** A descriptor the generator emits on `<Entity>Columns` (one per mapped column, plus reserved names such as `IdEq`) collides with another generated member.

In a table-per-hierarchy mapping, a subclass's `<SubStem>Columns` also holds the inherited columns.

**Fix.** Rename the member that produces the conflicting name. For a subclass, that member may be in
an ancestor.

### TORP0041: Invalid TenantId type or converter

Error, `Torpor.Mapping`. See [ADR-0013](../adr/0013-multi-tenancy.md).

> `TenantId '{0}' must be non-nullable Guid, or a non-nullable equatable value object explicitly converted to non-nullable Guid`

**Cause.** A `TenantId` member is not a non-nullable `Guid`, or a value object without an explicit converter to `Guid`.

**Fix.** Map a `Guid`, or a non-nullable equatable value object with `ConvertedBy<TConverter, Guid>()`.

### TORP0042: More than one TenantId

Error, `Torpor.Mapping`. See [ADR-0013](../adr/0013-multi-tenancy.md).

> `An entity has at most one TenantId; '{0}' is the second`

**Cause.** The mapping declares a second `TenantId`.

**Fix.** Keep one tenant member per entity.

### TORP0043: Global-to-tenant association

Error, `Torpor.Mapping`. See [ADR-0013](../adr/0013-multi-tenancy.md).

> `Global entity '{0}' cannot associate with tenant-scoped entity '{1}'`

**Cause.** A global entity (no `TenantId`) has an association with a tenant-owned entity. A global row cannot point into one tenant's rows.

**Fix.** Make the owner tenant-owned too, or drop the association and keep the key as a plain field.

### TORP0044: More than one Schema

Error, `Torpor.Mapping`. See [ADR-0002](../adr/0002-mapping-dsl.md).

> `A mapping calls Schema at most once; a table belongs to one schema`

**Cause.** The mapping calls `Schema(...)` twice.

**Fix.** Call it once; a table belongs to one schema.

### TORP0056: Invalid generated version

Error, `Torpor.Mapping`. See [ADR-0016](../adr/0016-database-generated-version.md), [ADR-0030](../adr/0030-converted-versions.md).

> `The generated version '{0}' must be a uint, a uint? or a struct converted to uint (ConvertedBy), mapped to the column "xmin" (PostgreSQL's row version); it is '{1}' on column '{2}'`

**Cause.** A version marked `Generated(VersionGeneration.Always)` is not a `uint`, a `uint?`, or a struct (nullable or not) converted to `uint`, mapped to the column `xmin`.

**Fix.** Use `Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always)`, `Version<uint?>`, or a struct (nullable or not) with `ConvertedBy` to `uint`.

### TORP0057: A system column is mapped as a writable column

Error, `Torpor.Mapping`. See [ADR-0016](../adr/0016-database-generated-version.md).

> `The column '{0}' of '{1}' is a PostgreSQL system column, which cannot be inserted or updated; map xmin with Version<uint>(…).Column("xmin").Generated(VersionGeneration.Always)`

**Cause.** A PostgreSQL system column (`xmin`, `ctid`, ...) is mapped as a writable column.

**Fix.** Map `xmin` as a generated version (see TORP0056); do not map other system columns.

### TORP0058: The version Generated argument is not a constant of VersionGeneration

Error, `Torpor.Mapping`. See [ADR-0016](../adr/0016-database-generated-version.md).

> `The generation of the version '{0}' must be a compile-time constant of VersionGeneration with a defined value (Never, Always)`

**Cause.** The argument of `Generated(...)` is not a compile-time constant of `VersionGeneration`.

**Fix.** Pass `VersionGeneration.Never` or `VersionGeneration.Always`.

### TORP0059: The OneToMany BatchSize is not a constant of at least 1

Error, `Torpor.Mapping`. See [ADR-0017](../adr/0017-fetch-strategies.md).

> `The batch size of the collection '{0}' must be a compile-time constant int of at least 1`

**Cause.** The argument of `.BatchSize(...)` is not a constant `int` of at least 1.

**Fix.** Pass a literal or a `const`, such as `.BatchSize(25)`.

### TORP0061: OneToMany has both Key and Inverse

Error, `Torpor.Mapping`. See [ADR-0019](../adr/0019-unidirectional-one-to-many.md).

> `The collection '{0}' declares both .Key(...) and .Inverse(...); the collection owns the key or the child's reference does, not both`

**Cause.** A `OneToMany` declares both `.Key(...)` and `.Inverse(...)`.

**Fix.** Choose one owner of the foreign key: the collection (`Key`) or the child's reference (`Inverse`).

### TORP0062: A key-owning OneToMany must cascade All and DeleteOrphans

Error, `Torpor.Mapping`. See [ADR-0019](../adr/0019-unidirectional-one-to-many.md).

> `The collection '{0}' owns its key, so removing a child deletes it and a child cannot outlive its owner: declare .Cascade(Cascade.All | Cascade.DeleteOrphans), exactly`

**Cause.** A key-owning collection (`.Key(...)`) does not cascade exactly `Cascade.All | Cascade.DeleteOrphans`. Its children cannot outlive it.

**Fix.** Declare `.Cascade(Cascade.All | Cascade.DeleteOrphans)`.

### TORP0063: A child has more than one owner of its key

Error, `Torpor.Mapping`. See [ADR-0019](../adr/0019-unidirectional-one-to-many.md).

> `The child '{1}' of the key-owning collection '{0}' is also {2}; two members would say who the parent is; use .Inverse for the bidirectional model, or give each child type one key-owning collection`

**Cause.** A child of a key-owning collection has another owner of its key: a second key-owning collection, or a `ManyToOne` back to a parent.

**Fix.** Use `.Inverse(...)` for the bidirectional model, or give each child type one key-owning collection.

### TORP0064: A [Flags] enum cannot be stored as text or as a native enum

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' is a [Flags] enum, so '{1}' cannot store it: a combination of flags is one integer. Store it as an integer (the default).`

**Cause.** A `[Flags]` enum is stored as text or as a native enum. A combination of flags is one integer.

**Fix.** Store it as an integer, the default (remove `AsString`/`AsNativeEnum`).

### TORP0065: Two enum members have the same value

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' has members that share one value ({1}), so '{2}' cannot choose a name for it. Store it as an integer, or give the members distinct values.`

**Cause.** Two members of the enum share one value, so a text or native storage cannot choose a name for it.

**Fix.** Store it as an integer, or give the members distinct values.

### TORP0066: The enum storage is declared twice

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `{0} declares how its value is stored more than once: use one of AsInteger, AsString, AsNativeEnum or ConvertedBy`

**Cause.** A member declares its storage more than once: two of `AsInteger`, `AsString`, `AsNativeEnum` and `ConvertedBy`.

**Fix.** Keep one.

### TORP0067: A ulong enum has no integer storage

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' is backed by ulong, which no PostgreSQL integer holds. Store it as text with AsString, or give it a smaller underlying type.`

**Cause.** An enum backed by `ulong` is stored as an integer; no PostgreSQL integer holds it.

**Fix.** Store it with `AsString`, or give the enum a smaller underlying type.

### TORP0068: The assembly names no reference type

Error, `Torpor.Mapping`. See [ADR-0022](../adr/0022-explicit-reference-state.md).

> `The reference '{0}' needs the domain's reference type, which this assembly names once with [assembly: ReferenceType(typeof(Reference<,>))] (ADR-0022); or map the member as the key alone with .KeyOnly()`

**Cause.** A `ManyToOne` field is not a key-only member, and the assembly does not name the domain's reference type.

**Fix.** Add `[assembly: ReferenceType(typeof(Reference<,>))]` once in the mapping assembly, or map the member with `.KeyOnly()`.

### TORP0069: The reference type does not have the shape Torpor reads

Error, `Torpor.Mapping`. See [ADR-0022](../adr/0022-explicit-reference-state.md).

> `The reference type '{0}' does not have the shape Torpor reads: {1}`

**Cause.** The type named by `[assembly: ReferenceType(...)]` does not have the shape Torpor reads. The message names the first rule it breaks.

**Fix.** Copy the reference type published in [references.md](../references.md), or fix the rule the message names.

### TORP0070: The reference type cannot be closed over the target and its key

Error, `Torpor.Mapping`. See [ADR-0022](../adr/0022-explicit-reference-state.md).

> `The reference type '{0}' cannot be closed over the target '{1}' and the key '{2}' of the reference '{3}': {4}`

**Cause.** The reference type's constraints do not admit the target and its key (for example a `where T : IIdentified<TId>` the target does not implement).

**Fix.** Implement the constraint on the target, or relax the reference type's constraint.

### TORP0071: The union's constructors take states that are not nullable

Warning, `Torpor.Mapping`. See [ADR-0022](../adr/0022-explicit-reference-state.md).

> `The reference type '{0}' is a union whose constructors take non-nullable state types: a switch over it without a null arm compiles silently and throws on default. Take Loaded<T>? and Unloaded<TId>? instead.`

**Cause.** The reference type is a `[Union]` whose constructors take non-nullable states, so a `switch` without a `null` arm compiles and throws on `default`. A warning.

**Fix.** Take `Loaded<T>?` and `Unloaded<TId>?` in the constructors, as the published type does.

### TORP0101: The OneToMany OptimisticLock is not a constant

Error, `Torpor.Mapping`. See [ADR-0024](../adr/0024-owner-version-on-collection-change.md).

> `The OptimisticLock of the collection '{0}' must be a compile-time constant bool`

**Cause.** The argument of `.OptimisticLock(...)` on a collection is not a constant `bool`.

**Fix.** Pass `true` or `false` as a literal or a `const`.

### TORP0102: Invalid native enum type name

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' is not a native enum type name: use an unquoted identifier or schema.identifier, with no white space or quotes and at most 63 bytes in each part`

**Cause.** The type name passed to `AsNativeEnum(...)` is not an unquoted identifier or `schema.identifier` of at most 63 bytes per part.

**Fix.** Pass a plain name, such as `"billing.order_status"`.

### TORP0103: An enum member name cannot be used

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' stores {1}; every member needs one non-empty name, unique among the members`

**Cause.** A text or native storage would give an enum member an empty name, or the same name as another member (a naming policy or custom names can do this).

**Fix.** Choose another naming policy, or give the members distinct names.

### TORP0104: The custom enum names cannot be read

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `The custom names are not usable: {0}`

**Cause.** The custom names passed to `AsString` or `AsNativeEnum` are not a lambda of `.Name(member, "name")` calls the generator can read.

**Fix.** Write the names as constant `.Name(...)` calls in the lambda.

### TORP0105: A native enum label is too long

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' would store the label '{1}' in a native enum, and PostgreSQL limits a label to 63 bytes`

**Cause.** A native enum label is longer than PostgreSQL's 63 bytes.

**Fix.** Shorten the member name, or give it a shorter custom name.

### TORP0106: An enum with no members cannot be stored

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `'{0}' declares no member, so no value could be stored or accepted. Give it a member, or map a different type.`

**Cause.** The enum declares no member, so no value could be stored.

**Fix.** Add a member, or map another type.

### TORP0107: The naming policy is not a value of EnumNaming

Error, `Torpor.Mapping`. See [ADR-0021](../adr/0021-enum-mappings.md).

> `{0} is not a value of EnumNaming; use one of its members`

**Cause.** The naming policy passed to `AsString` or `AsNativeEnum` is not a defined value of `EnumNaming`.

**Fix.** Use one of its members: `PascalCase`, `SnakeCase`, `KebabCase`, `UpperSnakeCase` or `AsDeclared`.

### TORP0110: Invalid component identifier

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `Component identifier '{0}' must be a readonly non-nullable struct implementing IEquatable<T> for itself`

**Cause.** The type of a `ComponentAsId` is not a readonly, non-nullable struct implementing `IEquatable<T>` for itself.

**Fix.** Declare the key as a `readonly record struct`.

### TORP0111: Nullable component identifier leaf

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `Component identifier leaf '{0}' must not be nullable`

**Cause.** A leaf of a composite identifier is nullable.

**Fix.** Make every leaf non-nullable.

### TORP0112: Key column count differs from the key's leaves

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `'{0}' names {1} column(s) for a key of '{2}' that has {3} leaf(s); name one column per leaf`

**Cause.** A composite reference (`Columns`) or a key-owning collection (`Key`) names a number of columns other than the number of leaves of the key.

**Fix.** Name one column per leaf, in the key's leaf order.

### TORP0113: Invalid composite column list

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `The columns of '{0}' must be one or more distinct non-empty compile-time string constants, written as arguments`

**Cause.** The column list of `Columns(...)` or `Key(...)` is empty, not made of constants, or repeats a column.

**Fix.** Pass distinct, non-empty string constants as arguments.

### TORP0114: Shared key column has another type than the key's leaf

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `The column '{0}' of '{1}' is shared with another member of the entity, but that member reads '{2}' and the key's leaf is '{3}'`

**Cause.** A column shared with the entity's own key has another provider type than the leaf of the referenced key, or another database type: one is a native enum and the other is text, or the two name different enum types. Names are compared as written, so `wing` and `public.wing` differ.

**Fix.** Make the two leaves the same type, stored the same way, or use a column of its own.

### TORP0115: Every key column is shared

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `Every column of '{0}' is mapped by another member, so it would write nothing; leave at least one column its own`

**Cause.** Every column of a composite reference or collection key is shared with another member, so it would write nothing.

**Fix.** Leave at least one column of its own.

### TORP0116: Column and Columns together

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `The reference '{0}' names its foreign key with both Column and Columns; use Column for a key of one column, Columns for a composite key`

**Cause.** A reference names its foreign key with both `Column` and `Columns`.

**Fix.** Use `Column` for a key of one column, `Columns` for a composite key.

### TORP0117: A shared column must be a key leaf

Error, `Torpor.Mapping`. See [ADR-0026](../adr/0026-composite-keys.md).

> `The column '{0}' of '{1}' is a column of {2}, which is not a leaf of the key; a composite reference or collection key shares a column only with a key leaf, because an update could change any other column alone`

**Cause.** A composite reference or collection key reuses a column of a member that is not a leaf of the entity's key (a plain field, a component, a `jsonb` member, a version). Only key leaves lend their columns.

**Fix.** Give the reference a column of its own, or make the shared column a key leaf.

### TORP0120: The member cannot be stored as jsonb

Error, `Torpor.Mapping`. See [ADR-0027](../adr/0027-jsonb-columns.md).

> `{0} cannot be stored as jsonb: {1}`

**Cause.** A member cannot be stored as `jsonb`: it also has `ConvertedBy` or an enum storage, it is an identifier, a tenant or a component field, or its type is one the driver already binds as a value (`string`, `byte[]`, `object`, an enum, a collection of a provider type).

**Fix.** Remove `AsJsonb` from such members, or wrap the value in a document class.

### TORP0121: The jsonb metadata cannot be read

Error, `Torpor.Mapping`. See [ADR-0027](../adr/0027-jsonb-columns.md).

> `The metadata of {0} must be the JsonTypeInfo<{1}> of Context.Default.Member of a JsonSerializerContext, or an accessible static JsonTypeInfo<{1}> member: {2}`

**Cause.** The argument of `AsJsonb(...)` is not readable metadata: not `Context.Default.Member` of a `JsonSerializerContext`, nor an accessible static `JsonTypeInfo<T>` member of the document type.

**Fix.** Pass the source-generated `JsonTypeInfo<T>`, such as `AppJsonContext.Default.Settings`, from a context the generated code can see.

### TORP0122: Invalid version converter provider type

Error, `Torpor.Mapping`. See [ADR-0030](../adr/0030-converted-versions.md).

> `The version '{0}' is stored as '{1}' by its converter; a counter version's converter stores int or long, and a generated version's (Generated(VersionGeneration.Always)) stores uint`

**Cause.** A converted version's converter uses a provider type that its version kind does not take. A counter version requires `int` or `long`; a generated version (`Generated(VersionGeneration.Always)`) requires `uint`.

**Fix.** Convert a counter version to `int` or `long`, and a generated `xmin` version to `uint`.

### TORP0123: Converted version is not a struct

Error, `Torpor.Mapping`. See [ADR-0030](../adr/0030-converted-versions.md).

> `The version '{0}' is a '{1}'; a converted version is a struct, nullable or not, such as a readonly record struct over the stored value`

**Cause.** A version with `ConvertedBy` is declared as a reference type or an enum rather than a struct or `Nullable<T>` of a struct.

**Fix.** Wrap the stored version in a `readonly record struct` (nullable or not) and pass a converter for that struct.

### TORP0135: The Mutable call cannot be read

Error, `Torpor.Mapping`. See [ADR-0032](../adr/0032-read-only-entities.md).

> `The Mutable call of '{0}' cannot be read: {1}`

**Cause.** The argument of `Mutable(...)` is not a compile-time constant `true` or `false`, or the mapping calls `Mutable` more than once (the second call is reported whether or not the first was readable). The reason says which.

**Fix.** Call `Mutable(false)` once, with a literal or a `const`; leave it out for a mutable entity.

### TORP0136: An immutable entity's collection never deletes orphans

Warning, `Torpor.Mapping`. See [ADR-0032](../adr/0032-read-only-entities.md).

> `'{0}' is immutable, so its collection '{1}' never deletes orphans`

**Cause.** An entity mapped `Mutable(false)` owns a collection whose cascade includes `DeleteOrphans`. A loaded immutable entity is read-only, and the flush refuses a changed collection of a read-only owner, so no member can ever be removed from it to become an orphan. The mapping is still generated.

**Fix.** Drop `DeleteOrphans` from the collection's cascade, or map the owner without `Mutable(false)` if its collections must change after its insert.

### TORP0150: Subclass mapping has no mapped root

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `'{0}' has no ClassMapping ancestor in this assembly; map its base class`

**Cause.** A `SubclassMapping<TSub>` has no mapped `ClassMapping<TRoot>` ancestor in the same
assembly.

**Fix.** Map the root base class with `ClassMapping<TRoot>` in the same assembly as the subclass
mapping.

### TORP0151: Hierarchy root has no discriminator

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The subclass mapping of '{0}' inherits from '{1}', whose ClassMapping declares no Discriminator`

**Cause.** A `SubclassMapping<TSub>` attaches to a `ClassMapping<TRoot>` that does not declare
`Discriminator<TDisc>("column")`.

**Fix.** Add `Discriminator<TDisc>("column")` to the root `ClassMapping<TRoot>`.

### TORP0152: Unsupported discriminator type

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Discriminator '{0}' uses unsupported type '{1}'; use string, int, char, or an enum`

**Cause.** `Discriminator<TDisc>` uses a nullable or unsupported type.

**Fix.** Use non-nullable `string`, `int`, `char`, or an enum.

### TORP0153: Subclass mapping lives in another assembly

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The subclass mapping of '{0}' must live in the same assembly as its root mapping '{1}'`

**Cause.** A `SubclassMapping<TSub>` derives from a `ClassMapping<TRoot>` mapped in a referenced
assembly.

**Fix.** Move the subclass mapping into the root mapping's assembly.

### TORP0154: Concrete hierarchy type omits DiscriminatorValue

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Concrete entity '{0}' in a TPH hierarchy must call DiscriminatorValue(value)`

**Cause.** A concrete root with `Discriminator` (even with zero subclasses) or a concrete subclass
omits `DiscriminatorValue`.

**Fix.** Call `DiscriminatorValue(value)` in the constructor.

### TORP0155: Abstract hierarchy type calls DiscriminatorValue

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Abstract entity '{0}' must not call DiscriminatorValue; only concrete types have rows`

**Cause.** An abstract root or abstract intermediate subclass calls `DiscriminatorValue`.

**Fix.** Remove `DiscriminatorValue`; only concrete types have rows.

### TORP0156: Entity has conflicting hierarchy mappings

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Entity '{0}' cannot have multiple mappings across ClassMapping and SubclassMapping ({1})`

**Cause.** An entity has both a `ClassMapping<T>` and a `SubclassMapping<T>`, or multiple
`SubclassMapping<T>` classes.

**Fix.** Keep exactly one mapping per entity type.

### TORP0157: Subclass mapping calls a root-only setting

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `SubclassMapping<{0}> cannot call '{1}'; declare it on the root ClassMapping`

**Cause.** A `SubclassMapping<TSub>` calls `Table`, `Schema`, `Id`, `ComponentAsId`, `Version`,
`TenantId`, `Mutable`, or `Discriminator`.

**Fix.** Declare those settings on the root `ClassMapping<TRoot>` only.

### TORP0158: Duplicate column in TPH hierarchy

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Column '{0}' is duplicated in hierarchy '{1}' ({2}), ignoring letter case`

**Cause.** A physical column name (ignoring letter case) is used more than once across the
discriminator, root, and subclass mappings of a TPH hierarchy.

**Fix.** Rename the column, or move a genuinely shared member to the common ancestor.

### TORP0159: Hierarchy has more than one key-owning collection

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Collection '{0}' targets '{1}'; hierarchy '{2}' already has a key-owning OneToMany`

**Cause.** More than one key-owning `OneToMany` collection (`Key(...)`, ADR-0019) targets entities
belonging to the same TPH hierarchy.

**Fix.** Keep at most one key-owning collection per TPH hierarchy.

### TORP0160: Invalid discriminator value

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The DiscriminatorValue of '{0}' must be a non-null compile-time constant assignable to '{1}'`

**Cause.** `DiscriminatorValue` is `null`, is not a compile-time constant, does not match the
root's discriminator type, or is declared on a root with no `Discriminator`.

**Fix.** Pass a non-null compile-time constant matching the root's `Discriminator<TDisc>`.

### TORP0161: Duplicate discriminator value

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Discriminator value '{0}' is already used in the TPH hierarchy rooted at '{1}' ({2})`

**Cause.** Two concrete types in the same TPH hierarchy declare the same discriminator value.

**Fix.** Assign a unique discriminator value to each concrete type.

### TORP0162: TPH hierarchy has no concrete mapped type

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `Hierarchy rooted at '{0}' has no concrete mapped type; map a concrete subclass`

**Cause.** An abstract root declares `Discriminator`, but no concrete subclass is mapped in the
hierarchy.

**Fix.** Map at least one concrete subclass with `SubclassMapping<TSub>`.

### TORP0163: TPH hierarchy exceeds 255 concrete types

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The TPH hierarchy rooted at '{0}' has {1} concrete mapped types, exceeding the maximum of 255`

**Cause.** A TPH hierarchy defines more than 255 concrete mapped types, exceeding the `byte`
`TypeTag` limit.

**Fix.** Split the hierarchy into separate tables.

### TORP0164: Repeated discriminator setting

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `'{0}' can be called at most once on '{1}'`

**Cause.** `Discriminator` or `DiscriminatorValue` is called more than once on the same mapping.

**Fix.** Keep one `Discriminator` on the root and one `DiscriminatorValue` per concrete type.

### TORP0165: Invalid discriminator enum storage

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The discriminator '{0}' has invalid enum storage: {1}`

**Cause.** An enum discriminator violates ADR-0021 rules (for example `[Flags]`, `ulong`, duplicate
member values, empty enum, invalid native enum type name, conflicting storage modifiers, or
combining `ConvertedBy`).

**Fix.** Use `AsInteger()`, `AsString(...)`, or `AsNativeEnum(...)` alone on a supported enum.

### TORP0166: Many-to-many over a hierarchy not supported yet

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).
Temporary: it goes away when many-to-many collections support hierarchies. It is reported for a
many-to-many only; session contexts take the types of a hierarchy.

> `{0} is not supported yet by table-per-hierarchy inheritance`

**Cause.** One of the following:

- a root mapping declares a `ManyToMany` (`SubclassMapping` has none);
- another mapping declares a `ManyToMany` of a type of a hierarchy.

**Fix.** Map the join table as an entity of its own, with a `ManyToOne` to each side.

### TORP0167: Hierarchy columns that no concrete type stores

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `'{0}' maps columns that no concrete type stores, which a hierarchy allows only when a concrete type has columns of its own`

**Cause.** An abstract subclass with no concrete type below it maps columns, and no concrete type of
the hierarchy has a column below the root. No row would ever write a subtype column, which the
runtime refuses at startup.

**Fix.** Map a concrete subclass below the abstract one, or remove the columns of the abstract
subclass.

### TORP0168: Abstract subclass with no concrete type below it

Warning, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `'{0}' is abstract and no concrete type below it is mapped, so it is not registered and cannot be queried`

**Cause.** A `SubclassMapping<TSub>` maps an abstract class, and no concrete class below it is
mapped. No row can be of it, so `TorporMappings.AddTo` does not register it, no `<SubStem>Columns`
is generated, and `Query<TSub>()` throws the "not registered" error. The rest of the hierarchy
works.

**Fix.** Map a concrete subclass below it, or remove the mapping.

### TORP0169: Discriminator value the column cannot store

Error, `Torpor.Mapping`. See [ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md).

> `The DiscriminatorValue of '{0}' cannot be stored: {1}`

**Cause.** A `DiscriminatorValue` of an enum discriminator is a value its column does not store. The
accepted values are those of the enum's storage (ADR-0021):

- as an integer, the default, the declared values;
- as an integer for a `[Flags]` enum, any combination of the declared bits, zero included;
- as text or as a native enum, the declared values.

**Fix.** Use a member of the enum, or for a `[Flags]` enum a combination of its members.

### TORP0170: The ManyToMany target is not mapped in this compilation

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The target '{1}' of the collection '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)`

**Cause.** The target of the collection has no mapping in this compilation, so there is no key and table to join to.

**Fix.** Map the target in the same assembly. A target mapped in another assembly cannot be read yet.

### TORP0171: Invalid ManyToMany join table

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collection '{0}' {1}`

**Cause.** The owning side does not name its join table with a non-empty constant, or the `.Inverse` side declares `.Table` or `.Schema`.

**Fix.** Name the table with `.Table("name")` on the owning side only.

### TORP0172: Invalid ManyToMany key columns

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collection '{0}' {1}`

**Cause.** The owning side lacks `.Key` or `.ManyToMany`, or the `.Inverse` side declares one of them.

**Fix.** Name both column lists on the owning side only: `.Key` for the owner's key and `.ManyToMany` for the target's.

### TORP0173: ManyToMany column count differs from the key's leaves

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `.{1}(...) of the collection '{0}' names {2} column(s) for a key of '{3}' that has {4} leaf(s); name one column per leaf`

**Cause.** A join key has more or fewer columns than the primary key it points at has leaves.

**Fix.** Name one column per key leaf, in the key's order.

### TORP0174: Duplicate ManyToMany join column

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collection '{0}' cannot use the join column '{1}': {2}`

**Cause.** A side names a column twice, two names differ only in letter case, a self-referential collection uses one column for both sides, or one side has no column of its own.

**Fix.** Give each side distinct columns. Only two different entities may share a column, such as a tenant key leaf, written identically on both sides.

### TORP0175: Shared ManyToMany join column has two types

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The shared join column '{1}' of the collection '{0}' holds '{2}' for the owner and '{3}' for the target`

**Cause.** A column shared by both join keys maps to a different provider or database type on each side.

**Fix.** Make the two key leaves use the same type, or give the sides separate columns.

### TORP0176: ManyToMany join table collides with another table

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The join table '{0}' of the collection '{1}' collides with {2}`

**Cause.** The join table is also the table of an entity, of an element collection or of another owning many-to-many, or differs from one only in letter case.

**Fix.** Use a table of its own, and map only one side as the owner; the other side uses `.Inverse`.

### TORP0177: The ManyToMany Inverse is not an owning ManyToMany of the target

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collection '{0}' names '{1}' as its inverse, but '{2}' has no owning ManyToMany field '{1}' of '{3}'`

**Cause.** `.Inverse` must name a `ManyToMany` field of the target that points back at this entity and is not itself inverse.

**Fix.** Name the owning field of the target, or remove `.Inverse` and map this side as the owner.

### TORP0178: Unsupported ManyToMany Cascade

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The cascade of the collection '{0}' {1}`

**Cause.** Targets are shared between owners, so a many-to-many collection cascades only `Cascade.None` or, on the owning side, `Cascade.Persist`. The value must be a compile-time constant.

**Fix.** Remove the cascade, or use `Cascade.Persist` on the owning side and delete targets explicitly.

### TORP0179: Invalid ManyToMany OptimisticLock

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The OptimisticLock of the collection '{0}' {1}`

**Cause.** `.OptimisticLock` is on the inverse side, which writes nothing, or its argument is not a compile-time constant.

**Fix.** Declare it on the owning side with `true` or `false`.

### TORP0180: Global-to-tenant ManyToMany

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `Global entity '{0}' cannot declare a ManyToMany to tenant-scoped entity '{1}'`

**Cause.** A global entity would read a tenant's rows through the join table without a tenant predicate.

**Fix.** Make the owner tenant-scoped, or remove the collection from the global entity.

### TORP0181: Invalid ManyToMany schema or tenant column

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collection '{0}' {1}`

**Cause.** `.Schema` or `.TenantColumn` is empty or not constant, the tenant column is also a key column, `.TenantColumn` is set although both entities are global, or `.TenantColumn` is on the inverse side.

**Fix.** Pass a non-empty constant that no key column uses, on the owning side of a tenant entity.

### TORP0182: Duplicate ManyToMany mapping

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The collections {0} of '{1}' {2}`

**Cause.** One owner maps the same target through the same join table twice, or two `.Inverse` collections name one owning field.

**Fix.** Keep one of the two collections.

### TORP0183: The ManyToMany BatchSize is not a constant of at least 1

Error, `Torpor.Mapping`. See [ADR-0035](../adr/0035-many-to-many-collections.md).

> `The batch size of the collection '{0}' must be a compile-time constant int of at least 1`

**Cause.** `.BatchSize` is not a compile-time constant `int` of at least 1.

**Fix.** Pass a constant of 1 or more, or remove the call.

### TORP0190: Invalid element collection field

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection field '{0}' must be a valid accessible IList<{1}> field name`

**Cause.** A `Bag<TElement>(field)` call names a missing, non-field, static, const, or wrongly
typed field (not `IList<TElement>`), or an invalid generated member name.

**Fix.** Declare an instance `IList<TElement>` field on the owner entity and pass its constant name.

### TORP0191: Invalid element collection table

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' has an invalid table or schema: {1}`

**Cause.** A `Bag` omits `.Table(...)`, repeats `.Table(...)`, or passes an empty or non-constant
table or schema name.

**Fix.** Call `.Table("name")` once with a non-empty constant, and pass a non-empty constant to
optional `.Schema("schema")`.

### TORP0192: Element collection table collides with another table

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The table '{0}' of element collection '{1}' collides with {2}`

**Cause.** An element collection's `(schema ?? "", table)` collides ordinally with a mapped entity
table or another element collection table.

**Fix.** Give each element collection a unique child table name in its schema.

### TORP0193: Element collection type is nullable

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' cannot hold nullable type '{1}'; bag elements must be non-nullable`

**Cause.** A `Bag<TElement>` uses a nullable element type such as `string?` or `int?`.

**Fix.** Use a non-nullable element type; individual leaves inside `.Component(...)` may still be
nullable.

### TORP0194: Unsupported element collection type

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' cannot hold type '{1}': {2}`

**Cause.** The element type is `object`, an array such as `byte[]`, a non-`readonly` struct, a
non-`sealed` or mutable class, or a type missing `IEquatable<TElement>`.

**Fix.** Use a provider value type, enum, `string`, `readonly struct` implementing
`IEquatable<TElement>`, or `sealed` class with only `readonly` instance fields and
`IEquatable<TElement>`.

### TORP0195: Invalid element collection component

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The component element collection '{0}' is invalid: {1}`

**Cause.** A `.Component(...)` element maps zero fields, leaves an instance field unmapped, marks
every leaf nullable, duplicates a leaf column name, or collides with `.Key(...)` or the tenant
column.

**Fix.** Map every instance field of the `readonly struct`, keep at least one leaf non-nullable,
and give each column a unique name distinct from the key and tenant columns.

### TORP0196: Disallowed modifier or leaf on element collection

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' cannot use '{1}': {2}`

**Cause.** A `Bag` uses a disallowed modifier or leaf such as scalar `AsJsonb`, `DeclaredOn`,
`ManyToOne`, `.KeyOnly()`, `Id`, `Version`, or a nested collection.

**Fix.** Remove the disallowed modifier or leaf; store `AsJsonb` lists directly on the owner entity
instead.

### TORP0197: Element collection must declare Element or Component

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' must call exactly one of .Element(...) or .Component(...)`

**Cause.** A `Bag` omits both `.Element(...)` and `.Component(...)`, or calls both.

**Fix.** Call `.Element(...)` for a scalar, enum, or converted element, or `.Component(...)` for a
`readonly struct` value object.

### TORP0198: Invalid element collection column

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The scalar element collection '{0}' has an invalid element column: {1}`

**Cause.** A scalar `.Element(...)` omits `.Column(...)`, passes an empty or repeated column name,
declares repeated or conflicting storage, omits `.ConvertedBy(...)` on a non-provider/non-enum
element type, or collides with `.Key(...)` or the tenant column.

**Fix.** Call `.Column("name")` once with a unique non-empty name, at most one storage or
converter modifier, and `.ConvertedBy<TConverter, TProvider>()` when the element is not a provider
type or enum.

### TORP0199: Invalid element collection tenant column

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The tenant column of element collection '{0}' is invalid: {1}`

**Cause.** `.TenantColumn(...)` is empty or non-constant, used on an owner without
`TenantId(...)`, or the effective tenant column collides ordinally with `.Key(...)`. (Collisions
with the element column or a component leaf report `TORP0198` or `TORP0195`; case-only differences
report `TORP0026`.)

**Fix.** Use `.TenantColumn(...)` only on `TenantId`-scoped owners with a unique non-empty column
name.

### TORP0200: OptimisticLock has no effect on this owner

Warning, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `'{0}' is {1}, so explicit OptimisticLock(true) on element collection '{2}' never fires`

**Cause.** `.OptimisticLock(true)` was written explicitly on an unversioned or `Mutable(false)`
owner whose version cannot be bumped. This warning does not block code generation.

**Fix.** Remove `.OptimisticLock(true)` or add a version to a mutable owner.

### TORP0201: Element collection has no Key

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The element collection '{0}' must declare .Key(...) with the owner foreign key column(s)`

**Cause.** A `Bag` omits `.Key(...)`.

**Fix.** Call `.Key(...)` with one foreign key column name per leaf of the owner's key.

### TORP0202: Element collection mapping lambda cannot be read

Error, `Torpor.Mapping`. See [ADR-0036](../adr/0036-element-collections.md).

> `The {0} mapping of element collection '{1}' cannot be read: {2}`

**Cause.** An `.Element(...)` or `.Component(...)` lambda is not a readable single-parameter call
chain, or passes a non-constant argument to a modifier inside it.

**Fix.** Pass a single-parameter lambda containing only DSL calls with compile-time constant
arguments.

### TORP0210: JSON wire shape cannot be inferred statically

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' cannot have nested JSON path descriptors inferred because {1}; use HasKey, Contains, or ContainsJson`

**Cause.** A custom `JsonConverter`, a custom `JsonConverterAttribute` subclass, a
`JsonConverterFactory`, or `ReferenceHandler.Preserve` wraps or replaces the JSON wire shape in a
way the generator cannot infer statically. This diagnostic is non-blocking (`NonBlockingTag`).

**Fix.** Query through `HasKey`, `Contains`, or `ContainsJson`, or use a recognized
`JsonStringEnumConverter` without a custom naming-policy argument.

### TORP0211: Static JsonTypeInfo metadata hides serializer options

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' uses non-context static metadata '{1}', so only root Contains, ContainsJson, IsNull, and IsNotNull descriptors are emitted`

**Cause.** `AsJsonb(...)` names a static `JsonTypeInfo<T>` field or property rather than
`Context.Default.Member` of a `JsonSerializerContext`, so serializer options and naming policies
cannot be read statically. This diagnostic is non-blocking (`NonBlockingTag`).

**Fix.** Pass `Context.Default.Member` of a `JsonSerializerContext` if you need typed nested
path descriptors.

### TORP0212: JSON schema expansion stopped at cycle or limit

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' stopped expanding nested JSON descriptors at '{1}': {2}`

**Cause.** Expanding the document graph hit a recursive type cycle, the maximum nesting depth
(`8`), or the per-column expanded-instance cap (`256`). This diagnostic is non-blocking
(`NonBlockingTag`).

**Fix.** No action is required; the stopped object still offers `HasKey`, `ContainsJson`,
`IsNull`, and `IsNotNull`.

### TORP0213: Invalid JSON serialization attribute argument

Error, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' has an unreadable or invalid JSON attribute argument on '{1}': {2}`

**Cause.** A JSON serialization attribute uses a non-constant argument, a NUL (`\0`) character in
a property or enum member name, an invalid `JsonSerializerDefaults` or `JsonIgnoreCondition`
value, an unreadable `[JsonConverter(...)]` argument, or an unsupported `JsonKnownNamingPolicy`
value (outside `0..5`).

**Fix.** Supply a valid compile-time constant without `\0` and a supported
`JsonKnownNamingPolicy`.

### TORP0214: Nested JSON descriptor member conflicts

Error, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `Generated JSON descriptor member '{0}' on '{1}' for '{2}' conflicts with {3}`

**Cause.** A generated nested JSON descriptor member name collides with a sibling member, a
reserved descriptor member (including `Of`, `Generated`, and `object` members), or its enclosing
descriptor class name (`CS0542`).

**Fix.** Rename the colliding CLR member on the document type (using `[JsonPropertyName]` if the
JSON wire name must stay unchanged).

### TORP0215: Duplicate JSON wire name

Error, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' has duplicate JSON wire name '{1}' between {2} and {3}`

**Cause.** Two serializable members on a document type (including `new`-shadowing members) or two
enum members (`[JsonStringEnumMemberName]`) resolve to the same JSON wire name.

**Fix.** Give each member a distinct wire name or mark the shadowed member `[JsonIgnore]`.

### TORP0216: String enum cannot be queried statically

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' omits typed scalar comparison for enum '{1}': {2}`

**Cause.** A string-serialized enum uses `[Flags]`, a custom `JsonStringEnumConverter` subclass,
a `JsonStringEnumConverter<TOther>` targeting a different enum type, duplicate underlying values,
or declares no members. This diagnostic is non-blocking (`NonBlockingTag`).

**Fix.** Use `HasKey`, `Contains`, or `ContainsJson`, or serialize the enum numerically or with
standard `JsonStringEnumConverter<TEnum>`.

### TORP0217: JSON type has polymorphic or extension members

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' uses {1}; derived or extension keys are not statically enumerated (use HasKey, Contains, or ContainsJson)`

**Cause.** A document type or member uses `[JsonPolymorphic]`, `[JsonDerivedType]`, or
`[JsonExtensionData]`, so derived or dynamic keys are not statically enumerated. This diagnostic
is non-blocking (`NonBlockingTag`).

**Fix.** Query base-type members directly, and use `HasKey`, `Contains`, or `ContainsJson` for
derived or extension keys.

### TORP0218: JSON leaf type has no typed comparison descriptor

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' omits a typed descriptor for '{1}' ({2}): {3}`

**Cause.** A root or nested member uses an unsupported leaf or non-object type (`TimeSpan`,
`ulong`, `ulong` enum, `Uri`, `System.Version`, `JsonElement`, `JsonDocument`, `JsonNode`,
`JsonObject`, `JsonArray`, `JsonValue`, `byte[]`, `Half`, `Int128`, `UInt128`, `char`, `object`,
an interface, delegate, type parameter, or `ref struct`, or a non-`string`-key dictionary) or a
nested type not visible to generated code. This diagnostic is non-blocking (`NonBlockingTag`).

**Fix.** Query with `HasKey`, `Contains`, or `ContainsJson`, or expose a supported visible type.

### TORP0219: Default value omitted from JSON

Info, `Torpor.Mapping`. See [ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `'{0}' has WhenWritingDefault on non-nullable value type '{1}' ('{2}'): default values are omitted from JSON, so Eq(default) misses them, IsNull() matches them, and HasKey returns false`

**Cause.** `JsonIgnoreCondition.WhenWritingDefault` applies (globally or per-member) to a
non-nullable value type, so default values such as `0` or `false` are omitted from stored JSON.
This diagnostic is non-blocking (`NonBlockingTag`).

**Fix.** Keep in mind that `Eq(default)` misses omitted rows, `IsNull()` matches them, and
`HasKey` returns `false`; make the member nullable or drop `WhenWritingDefault` if defaults must be
distinguishable from absence.

## Projections

Reported on a `Transformers.AliasToBean<T>()` call and on the projected type ([queries](queries.md#projections)).

### TORP0045: AliasToBean type argument is not concrete

Error, `Torpor.Projections`. See [ADR-0006](../adr/0006-query-runtime-contract.md), [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Transformers.AliasToBean<{0}>() cannot be replaced at build time because '{0}' is not a concrete type here; call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>()`

**Cause.** `Transformers.AliasToBean<T>()` is called where `T` is a type parameter, so the generator cannot write its projection.

**Fix.** Call `AliasToBean<T>()` where `T` is a concrete class and pass the `ResultTransformer<T>` down, or implement `IProjection<T>` and pass `ResultTransformer<T>.Generated<TProjection>()`.

### TORP0046: AliasToBean is referenced without being called

Error, `Torpor.Projections`. See [ADR-0006](../adr/0006-query-runtime-contract.md), [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Transformers.AliasToBean<{0}> is used as a method group, which cannot be replaced at build time; call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>()`

**Cause.** `Transformers.AliasToBean<T>` is used as a method group, which cannot be intercepted.

**Fix.** Call it: `Transformers.AliasToBean<T>()`. The ways out of TORP0045 also apply.

### TORP0047: AliasToBean call cannot be intercepted

Error, `Torpor.Projections`. See [ADR-0006](../adr/0006-query-runtime-contract.md), [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `This Transformers.AliasToBean<{0}>() call cannot be replaced at build time (for example inside an expression tree); call AliasToBean<T>() where T is a concrete class and pass the ResultTransformer<T> down, or implement IProjection<T> by hand and pass ResultTransformer<T>.Generated<TProjection>()`

**Cause.** The `AliasToBean<T>()` call cannot be intercepted, for example inside an expression tree.

**Fix.** Move the call out to a local or a field. The ways out of TORP0045 also apply.

### TORP0048: Projected type is not accessible to the generated code

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Type '{0}' is not accessible to the generated projection; declare it and its type arguments internal or public, outside private, protected and file types`

**Cause.** The projected type, or one of its type arguments, is `private`, `protected` or `file`.

**Fix.** Declare it `internal` or `public`.

### TORP0049: Projected type is abstract

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Type '{0}' is abstract, so no row can become one; project a concrete class`

**Cause.** The projected type is abstract.

**Fix.** Project a concrete class or record.

### TORP0050: Projected type has no public constructor

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Type '{0}' has no public constructor the generated projection can call; project a DTO, or read the entity with AddEntity<T>()`

**Cause.** The projected type has no public constructor.

**Fix.** Give the DTO a public constructor. To read an entity, use `AddEntity<T>()` instead.

### TORP0051: Projected type is not a class

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `'{0}' is not a class with members to fill; project a concrete class or record, or read a single column with List<T>() or UniqueResult<T>()`

**Cause.** The projected type is not a class: a struct, an interface or a scalar.

**Fix.** Project a class or record. For one column, use `List<T>()` or `UniqueResult<T>()`.

### TORP0052: Projected type has more than one candidate constructor

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Type '{0}' has {1} public constructors and none is the primary constructor of a record declared in this project; leave one public constructor`

**Cause.** The projected type has several public constructors and none is the primary constructor of a record declared in this project.

**Fix.** Leave one public constructor, or project a record.

### TORP0053: Two members accept the same column name

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Members '{0}' and '{1}' of '{2}' both accept column '{3}' (names are compared ignoring letter case), so a column could fill either`

**Cause.** Two members of the projected type accept the same column name (names are compared ignoring case, and snake_case matches too), so a column could fill either.

**Fix.** Rename one member.

### TORP0054: Member nullability is unknown

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Nullability of member '{0}' of '{1}' is unknown because nullable annotations are disabled where it is declared; enable nullable reference types (#nullable enable) there`

**Cause.** A member of the projected type is declared where nullable reference types are disabled.

**Fix.** Enable nullable reference types where it is declared.

### TORP0055: Required member is not public

Error, `Torpor.Projections`. See [ADR-0015](../adr/0015-dto-projection-runtime-shape.md).

> `Required member '{0}' of '{1}' is not public with a public setter, and the generated projection fills public members only; make it public, or mark the constructor [SetsRequiredMembers]`

**Cause.** A `required` member of the projected type is not public with a public setter. The projection fills public members only.

**Fix.** Make it public, or mark the constructor `[SetsRequiredMembers]`.

## Session contexts and repositories

Reported on a class with `[Aggregate]`, its repository parts and their partial methods ([queries](queries.md#repositories-and-signature-queries)).

### TORP0072: The class cannot be a session context

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}' has [Aggregate] but cannot be a session context: {1}; declare it as 'public sealed partial class {0}' and let the generator add the base class and the constructor`

**Cause.** A class with `[Aggregate]` cannot be a session context. The message says why: not partial, static, generic, a record, a base class of its own, a primary constructor, a constructor taking `ISession`, nested in a non-partial type, or file-local.

**Fix.** Declare it `public sealed partial class Name;` and let the generator add the base class and the constructor.

### TORP0073: The aggregate cannot have a repository

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}' is listed as an aggregate of '{1}' but {2}`

**Cause.** An `[Aggregate(typeof(T))]` names an entity with no `ClassMapping` in this assembly, or an
abstract subclass of a table-per-hierarchy mapping with no concrete type below it
([`TORP0168`](#torp0168-abstract-subclass-with-no-concrete-type-below-it)). No row can be of such a
class, so it has no repository. The message says which.

**Fix.** Put the context in the assembly of its mappings, or map the entity there. For an abstract
subclass, map a concrete type below it, or remove the `[Aggregate]`.

### TORP0074: Two aggregates produce the same member or are the same entity

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Aggregates '{0}' and '{1}' of '{2}' {3}; list each entity once, and set Property = "…" or Repository = "…" on one [Aggregate] when two entities share a name`

**Cause.** Two `[Aggregate]` attributes name the same entity, or two entities produce the same property or repository name.

**Fix.** List each entity once. When two entities share a simple name, set `Property = "..."` or `Repository = "..."` on one attribute.

### TORP0075: The aggregate is a child of a cascading collection

Warning, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}' is listed as an aggregate of '{1}', but it is a child of the collection {2}.{3} (Cascade.All | Cascade.DeleteOrphans) and its rows are normally reached through '{2}'; remove the [Aggregate], or suppress this warning if '{0}' is also read on its own`

**Cause.** An aggregate is the child of a cascading collection (`Cascade.All | Cascade.DeleteOrphans`), so its rows are normally reached through the owner. A warning.

**Fix.** Remove the `[Aggregate]`, or suppress the warning if the entity is also read on its own.

### TORP0076: The repository is of an entity that is not an aggregate

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}.{1}' declares partial methods, but {2} or implement them by hand`

**Cause.** A nested `<Entity>Repository` class declares partial methods, but the entity is not an aggregate of the context (or its repository was renamed).

**Fix.** Add `[Aggregate(typeof(Entity))]`, use the repository's chosen name, or implement the methods by hand.

### TORP0077: The method cannot be a repository query

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md), [ADR-0032](../adr/0032-read-only-entities.md).

> `'{0}' cannot be a repository query: {1}; a repository query is a partial instance method with value parameters, at most one CancellationToken, and one of: no attribute (equality filters by parameter name), [Query] or [Sql]; write anything else by hand over Query()`

**Cause.** A partial method cannot be a repository query: it is generic, returns by reference, has `ref`/`in`/`out` parameters, more than one `CancellationToken`, two query attributes, or redeclares a generated member. An `Association<TEntity>` parameter is refused on a count or exists query, on a `[Query]` with a `select` of a member or a `new`, when it is nullable or of another entity than the query reads, and on a `[Sql]` method. A `Page` parameter is refused on a count or exists query, on one that returns a single entity or a single selected value, when it is nullable or optional (it has a default value or `[Optional]`), when there are two, and on a `[Sql]` method. A `[Sql]` method is also refused when it sets `RefreshEntity` to a value `EntityRefresh` does not define, sets `RefreshEntity` or `ReadOnly = true` but returns no entity (a DTO, a scalar or a command tracks nothing, so it has nothing to refresh and no mode to set), or sets `RefreshEntity` to `Version` for an entity without a version. The reason in the message says which.

**Fix.** Write a partial instance method with value parameters and at most one `CancellationToken`, with no attribute, `[Query]` or `[Sql]`. Write anything else by hand over `Query()`. Take a `Page` only in a signature or `[Query]` method that returns `ValueTask<IList<T>>`; in `[Sql]` write `LIMIT :take OFFSET :skip` and take two `int` parameters. Drop `RefreshEntity` or `ReadOnly` from a `[Sql]` method that returns no entity, and use `Full` for an entity without a version.

### TORP0078: The return type is not one a repository query produces

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}' returns '{1}'{2}`

**Cause.** The return type is not one the query kind produces (the message lists them), it is declared where nullable annotations are disabled, or a signature or `[Sql]` method returns rows of an abstract subclass with no concrete type below it ([`TORP0168`](#torp0168-abstract-subclass-with-no-concrete-type-below-it)), which no row can be of.

**Fix.** Return `ValueTask<IList<T>>`, `ValueTask<T?>`, `ValueTask<T>`, `ValueTask<long>` or `ValueTask<bool>` for a signature query; `[Query]` with a `select` of a member or a `new` returns those values or DTOs, and `[Sql]` also takes scalars, DTOs and `ValueTask`. For rows of a subclass no row can be of, map a concrete type below it, or remove the method.

### TORP0079: The query returns another entity than the one it reads

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `{0}`

**Cause.** A signature or `[Query]` method returns rows of another entity than the one it reads, or a `[Query]` reads another repository's root (`from c in Customers` in the order repository).

**Fix.** Return the repository's entity and read its own root, move the query to the other entity's repository, or use `[Sql]`.

### TORP0080: The parameter matches no mapped member, or not exactly one

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Parameter '{0}' of '{1}' {2}, so it cannot be an equality filter; the members are: {3}; use [Query] or [Sql] for anything else, or write it by hand over Query()`

**Cause.** A parameter of a signature query names no mapped member (ignoring case), or matches more than one, or two parameters name one member.

**Fix.** Name the parameter after a mapped member (`status`, `customerId`, `totalCurrency`). For anything else, use `[Query]`, `[Sql]` or write the query by hand.

### TORP0081: The parameter's type does not compare with the member

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Parameter '{0}' is '{1}', but {2}`

**Cause.** The parameter's type is neither the member's domain type nor a type C# converts to it implicitly (a nullable parameter is refused). In `[Query]`, `values.Contains(o.Member)` takes a non-nullable array or collection of exactly the member's type, and an `Association<TEntity>`, a `Page` or a `CancellationToken` is not a value.

**Fix.** Declare the parameter with the member's type; for a null test write `o.Member == null`.

### TORP0082: The member cannot be compared

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md),
[ADR-0037](../adr/0037-jsonb-criteria-queries.md).

> `{0}: '{1}' cannot be compared: {2}`

**Cause.** The member a query names cannot be compared: a database-generated version (`xmin`), a
`jsonb` document column in a signature or `[Query]` method, or a whole component in `[Query]` or in a `[Sql]` placeholder.

**Fix.** Filter on another member, use `<Entity>Columns.<Column>` in criteria or a hand-written
repository method for `jsonb` documents, or name one member of the component
(`{o.Total.Amount}`).

### TORP0083: The SQL placeholder is malformed

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `SQL: {0}`

**Cause.** A `[Sql]` placeholder is malformed: bad text inside braces, an unclosed quote or comment, an alias registered for two entities, or an alias equal to an entity's name.

**Fix.** Fix the placeholder. Write literal braces as `{{` and `}}`.

### TORP0084: The SQL placeholder names no mapped entity or alias

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `SQL placeholder '{0}' {1}; entities: {2}; aliases registered with {Entity alias}: {3}`

**Cause.** A `[Sql]` placeholder names neither a mapped entity nor a registered alias, or a simple name two mapped entities share.

**Fix.** Use a mapped entity's name (namespace-qualified when ambiguous), or register the alias with `{Entity alias}`.

### TORP0085: The entity has no such mapped member

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `{0}: '{1}' has no mapped member '{2}'; the members are: {3}`

**Cause.** A `[Sql]` placeholder or a `[Query]` path names a member the entity does not map. In `[Query]` a component's field is written through the component (`o.Total.Amount`, not `o.TotalAmount`).

**Fix.** Use one of the members the message lists.

### TORP0086: The SQL names a parameter the method does not have

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `SQL: ':{0}' is not a parameter of '{1}'; the parameters are: {2}; a cast is written '::', and a ':' that is not a parameter is followed by a space`

**Cause.** A `:name` in the SQL is not a parameter of the method.

**Fix.** Add the parameter, or fix the name. A cast is written `::`; a `:` that is not a parameter is followed by a space.

### TORP0087: The parameter is not used by the query

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Parameter '{0}' of '{1}' is not used by its query`

**Cause.** A value parameter of a `[Sql]` or `[Query]` method is not used by its query.

**Fix.** Use it, as `:name` in SQL and by its bare name in `[Query]`, or remove it.

### TORP0088: The parameter is a type SQL cannot bind

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Parameter '{0}' is '{1}', {2}`

**Cause.** A `[Sql]` parameter has a type that SQL cannot bind. The message ends in one of two ways:

- `a mapped entity` or `a mapped component`, `which SQL cannot bind; pass its identifier or one of its members`;
- `which is SQL text, not a value; a [Sql] method takes values only, so write this query by hand with CreateSQLQuery`, for a `SqlFragment`, `SqlFragment?`, `SqlFragment[]` or `List<SqlFragment>` ([ADR-0042](../adr/0042-native-sql-parts.md)).

**Fix.** Pass the identifier of the entity, or one of its members. A method that composes SQL is written by hand, with [`CreateSQLQuery`](queries.md#native-sql).

### TORP0089: The query has a syntax error

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: {0}`

**Cause.** The text of `[Query]` is not a C# query expression. The message carries the compiler's own id and message, on the token it stopped at, or names the text left over after the query. A preprocessor directive in the text (`#if`, `#region`) is refused too: the text is read without the symbols of the project, so it could drop a filter.

**Fix.** Write `from o in Orders where … orderby … select o`; `and`, `or`, `desc` are written `&&`, `||`, `descending`.

### TORP0090: The query reads no repository of the context

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: '{0}' is not a repository of '{1}'; known: {2}; write 'from {3} in {4}'`

**Cause.** The source after `in` is not a repository property of the context (an entity's type name, for one).

**Fix.** Name the repository's own property, such as `from o in Orders`.

### TORP0091: The query names neither its range variable nor a parameter

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: '{0}' is neither the range variable '{1}' nor a parameter of '{2}'{3}`

**Cause.** A name in the text is neither the range variable nor a parameter of the method. A query captures nothing.

**Fix.** Add the value to the method's parameters, or write the member through the range variable (`o.Status`).

### TORP0092: The query uses a construct [Query] does not support

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: {0} is not supported yet{1}; [Query] supports 'from', 'where', 'orderby' and 'select' (the range variable, a member or 'new' of members), comparisons (==, !=, <, <=, >, >=) of a member or a function with a parameter, an enum constant or a literal of its own type, '== null' and '!= null', &&, ||, ! and parentheses, values.Contains(o.Member), ToLower, ToUpper, StartsWith, EndsWith, Contains and ?? on a string member, and the functions lower, upper, trim, length, coalesce, starts_with, like and those [SqlFunction] declares; use [Sql] for anything else`

**Cause.** The text parses as C#, but holds what `[Query]` does not translate. The message names it, says what to write where one line can, and lists what is supported.

**Fix.** Rewrite it as the message says, write criteria by hand over `Query()`, or use `[Sql]`.

### TORP0093: The query names no known SQL function

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: '{0}' is not a known SQL function; known: {1}; declare others with [SqlFunction] on the context, or use [Sql]`

**Cause.** The query calls a name that is neither a built-in function nor one the context declares.

**Fix.** Use one of the names listed, declare the database function with `[SqlFunction]` on the context, or write the query in `[Sql]`.

### TORP0094: A function of the query takes other arguments

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `Query: {0}`

**Cause.** A function is called with another number of arguments than it takes, or with an argument of another type. A text function takes `string` members only, not a value object or an enum stored as text. A column with a converter is taken only as the first argument of `coalesce`, and beside it the second is a parameter or a literal.

**Fix.** Give the arguments the message names, or compare the member without the function.

### TORP0095: A [SqlFunction] declaration cannot be used

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `[SqlFunction("{0}")] on '{1}' cannot be used: {2}`

**Cause.** The name, the result type or an argument type is null, the name is not an identifier or `schema.identifier`, it is declared twice with the same number of arguments, it hides a built-in, a type is not one `[Query]` checks: the types one column holds without a converter, not nullable, or it is a `schema.Contains` with one argument, which is read as `values.Contains(o.Member)`.

**Fix.** Correct the declaration the message names. A query that calls a refused declaration reports
nothing of its own for that call: its method throws until the declaration is fixed. A mistake that
stops the build before it reaches the call is still reported, such as an unknown member in an earlier
term, or a comparison whose two sides read the row.

### TORP0096: The name given to an aggregate's repository cannot be used

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `{0} cannot name the {1} of '{2}' in '{3}': {4}; {5}`

**Cause.** A property or repository name given to an aggregate (or its default) cannot be used: not an identifier, the context's own name, a member of `SessionContext` or `object`, or the aggregate's other name.

**Fix.** Set `Property = "..."` or `Repository = "..."` on the `[Aggregate]` to a name the context can declare.

### TORP0097: The partial method is not written as a repository query

Info, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}' carries [{1}], so Torpor does not write it as a repository query; another generator must implement it, or the attribute must be removed`

**Cause.** A partial method in a repository carries an attribute that is not Torpor's (for example `[GeneratedRegex]`), so Torpor leaves it to another generator. Information only.

**Fix.** Nothing, if another generator implements it; otherwise remove the attribute.

### TORP0098: The repository part is more accessible than what it exposes

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}.{1}' is declared {2}, but its members expose {3}, which is less accessible; declare the part as internal`

**Cause.** Your repository part is more accessible (for example `public`) than the entity or identifier its members expose.

**Fix.** Declare the part `internal`, or make the entity public.

### TORP0099: The repository part cannot be generated

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}.{1}' cannot be a repository: {2}; declare a non-static, non-abstract partial class without a primary constructor and let the generator add its constructor`

**Cause.** Your repository part cannot be generated: it is static, abstract, a record, or declares a primary constructor.

**Fix.** Declare a non-static, non-abstract `partial class` without a primary constructor; the generator adds its constructor.

### TORP0100: The member cannot replace a public instance generated member

Error, `Torpor.Context`. See [ADR-0023](../adr/0023-session-context-and-repositories.md).

> `'{0}.{1}.{2}' is {3} and cannot replace the public instance {5} '{4}'; declare a public instance member or rename it`

**Cause.** A member you wrote in the repository part has the name of a generated public member (`Session`, `Get`, `Add`, ...) but is not a public instance member, so it cannot replace it.

**Fix.** Make it a public instance member, or rename it.

### TORP0230: SQL drops the null rows that C# would keep

Warning, `Torpor.Context`. See [ADR-0038](../adr/0038-compiled-linq-queries.md), Decision 4.

> `Query: '{0}' can be null, and SQL drops its null rows from this test, where C# would keep them; {1}`

**Cause.** A `where` clause can keep, in C#, a row that holds null in a column, and SQL drops it:
`!=`, or another comparison or `Contains` under a `!`. The clause is judged as a whole, one column at a
time, so `o.Member != x && o.Member == y` is not warned (`== y` drops the null row in C# too) and
`o.Member != x || !(o.Member == null)` is. There is one warning per column and clause, on a
comparison that causes it. A built-in function that reads two nullable columns, as
`!starts_with(o.Member, o.Other)` does, is not warned, although SQL drops the rows where either is
null: test the columns yourself. `coalesce` and the functions `[SqlFunction]` declares are never
warned: the build does not know what they answer for a null.

`{1}` is the advice, which depends on whether the comparison is under an odd number of `!`:

- no, or an even number: `write this test as '(... || o.Member == null)' to keep them, or as '(... && o.Member != null)' to say they are not wanted`
- an odd number: `write this test as '(... && o.Member != null)' to keep them, or as '(... || o.Member == null)' to say they are not wanted`

**Fix.** Write the comparison the message points at with the test it gives, so `!(o.Member == x)`
becomes `!(o.Member == x && o.Member != null)` to keep the null rows, or suppress the warning.

A comparison written twice in one clause is read as two that do not depend on each other, so a
clause can be warned for a combination that cannot happen.

### TORP0290: The selected column may be null

Error, `Torpor.Context`. See [ADR-0041](../adr/0041-projections-in-criteria.md).

> `{0}`

**Cause.** A `select` of a `[Query]` puts a column that may hold NULL into a return type or member that is not nullable. A `where` that tests for null does not silence it.

**Fix.** Declare the return type or the member with `?`.

### TORP0291: The type is not the selected column's

Error, `Torpor.Context`. See [ADR-0041](../adr/0041-projections-in-criteria.md).

> `{0}`

**Cause.** A `select` puts a column into a return type or member of another type. No numeric conversion applies.

**Fix.** Declare the column's type or its nullable form.

### TORP0292: The 'new' of 'select' does not match the return type

Error, `Torpor.Context`. See [ADR-0041](../adr/0041-projections-in-criteria.md).

> `{0}`

**Cause.** The `new` creates another class than the method returns, or its arguments do not match the constructor and members of the class: a missing or extra argument, or a property that cannot be set once.

**Fix.** Match the constructor's parameters by position, or name settable properties in an initializer. The two are not mixed: when a member outside the constructor must be filled beside a parameter that no initializer can set, write criteria with a projection list, or `[Sql]`. Remove a value past the last parameter when the class has no member outside the constructor to take it.

## Runtime errors of read-only entities

These are not build diagnostics but the `InvalidOperationException`s a session throws for a
read-only entity ([ADR-0032](../adr/0032-read-only-entities.md), Decision 8). Each message names the
entity type, the identifier and the remedy.

| Call | Thrown when | Remedy the message names |
|---|---|---|
| `IsReadOnly(entity)`, `SetReadOnly(entity, …)` | the session does not track the instance (never seen, or deleted by a flush), or does not map its type | load it or add it first |
| `SetReadOnly(entity, …)` | a flush is writing that entity | call it outside the flush |
| `SetReadOnly(entity, false)` | the type is mapped `Mutable(false)` | map it without `Mutable(false)`, or change its row with a native `ExecuteUpdate` |
| `Lock(entity, LockMode.Force)`, `Get(id, LockMode.Force)` in a read-only call | the instance is read-only, and `Force` would update its version | make it writable with `SetReadOnly(entity, false)` first; for a `Mutable(false)` type, lock its row with `LockMode.Upgrade`, which writes nothing |
| `Flush`, `FlushAsync` | a collection of a read-only owner changed | make the owner writable first, then change the collection; a `Mutable(false)` owner's collections change only before its insert |

A `NotSupportedException` from a generated `BindUpdate` naming an entity mapped `Mutable(false)`
means an update reached a type that is never updated; the session never sends one.

## Runtime errors of stateless sessions

These are not build diagnostics either: the exceptions an `IStatelessSession` throws
([ADR-0033](../adr/0033-stateless-session.md), Decision 9; [sessions](sessions.md#stateless-sessions)).
Each message names the entity type, and the identifier where there is one. No build-time diagnostic
is needed: what a stateless session refuses depends on the call, not on the mapping, except the
insert of the child of a key-owning collection, which the generator could see only at a call site
whose type argument is known (and `Mutable(false)` and an entity with nothing to update, which it
could see there too). A run-time refusal with a precise message serves better. TORP0140 to TORP0144
stay reserved for a stateless context or such a call-site check.

| Call | Exception | Thrown when |
|---|---|---|
| `Insert`, `InsertMultiple` | `InvalidOperationException` | the entity is the child of a key-owning collection ([ADR-0019](../adr/0019-unidirectional-one-to-many.md)): its owner's key is not part of it, so it can only be inserted through its owner in an `ISession` |
| `Update`, `UpdateMultiple` | `InvalidOperationException` | the entity is mapped `Mutable(false)` ([ADR-0032](../adr/0032-read-only-entities.md)), or has no column to set (only its key and tenant, and no version); in a table-per-hierarchy mapping ([ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md)) each element's concrete type is checked, and one such element refuses the whole call before any statement |
| any write, `Refresh` | `InvalidOperationException` | the runtime class of the entity is not a mapped type of its hierarchy; a write is refused before any statement, a `Refresh` after its `SELECT` |
| `Get`, `Refresh`, `Query<T>()`, `CreateSQLQuery().AddEntity<T>()` on a hierarchy | `WrongClassException` | the row's discriminator is null or unmapped, the row read by a `Get` or `AddEntity` of a subclass is not of that subclass or one below it, or the refreshed row is no longer of the instance's class (`WrongClassException` derives from `InvalidOperationException`) |
| `Update`, `UpdateMultiple`, `Delete`, `DeleteMultiple` | `StaleObjectStateException` | no row matched the key, the version and the tenant: the row changed, was deleted, never existed or belongs to another tenant |
| any write | `TenantMismatchException` | the entity belongs to another tenant, or a loaded reference target it holds belongs to another tenant or has none (an entity with no tenant is filled, not refused; a target with none is refused in every write, since nothing would verify it), at admission, and again when it is bound |
| `InsertMultiple`, `UpdateMultiple`, `DeleteMultiple` | `ArgumentException` | an element is `null`; the message names its position |
| enumerating, reading, or mutating an unfetched collection of an entity read statelessly | `LazyInitializationException` | the entity was read by an `IStatelessSession` without fetching that collection, which never loads collections lazily |
| mutating a collection fetched via `Query<T>().Fetch(collection)` on an `IStatelessSession` | `NotSupportedException` | `Add`, `Insert`, `Remove`, `RemoveAt`, `Clear`, or indexer set was called on a fetched stateless collection, which is read-only because a stateless session never writes collection changes |
| `Get`, `Refresh`, `Query<T>()` | `InvalidOperationException` | a row lock was requested outside a user transaction, `Get` or `Refresh` was called with `LockMode.Force`, or an explicit global session tried to read a tenant-scoped entity (`Query<T>().SetLockMode(LockMode.Force)` throws `ArgumentOutOfRangeException`) |
| `Refresh`, or `Query<T>().Fetch(reference)` | `ObjectNotFoundException` | no row with that identifier is visible to the session (missing or belongs to another tenant) |
| `CreateSQLQuery().AddEntity<T>()` | `TenantMismatchException` | the SQL returned a row belonging to another tenant |
| `UniqueResult`, `UniqueResultAsync` | `NonUniqueResultException` | rows with more than one distinct identifier matched (or more than one scalar/projected row) |
| any call | `InvalidOperationException` | the session is faulted ("The stateless session must be discarded..."), or a statement of the session is still reading (calling a disposed session throws `ObjectDisposedException`) |

A write that applied and whose version could not be accepted, or a failed driver call (read or write),
affects session state and transactions according to the failure table in
[sessions](sessions.md#failures-and-the-state-of-the-session); non-driver read errors such as
`ObjectNotFoundException`, converter failures during hydration, and `NonUniqueResultException` leave
the session `Open` and its own transaction committable.

## Suppressions

These are not diagnostics but suppressions. `MappedFieldSuppressor`, in the `Torpor` package's
analyzer assembly next to the mapping generator, hides the compiler's and the IDE's field-use
warnings on an instance field that a mapping maps: the generated accessors write and read the
field, and the compiler does not see them ([ADR-0002](../adr/0002-mapping-dsl.md), amendment
"Diagnostics on mapped fields"; [specification §6](../specification.md#6-package-layout)).

| Suppression | Suppresses | Justification |
|---|---|---|
| TORPS0001 | CS0649 | Torpor hydration assigns this mapped field through a generated accessor. |
| TORPS0002 | CS0169 | Torpor persistence uses this mapped field through a generated accessor. |
| TORPS0003 | IDE0044 | Torpor hydration writes this mapped field after construction through a generated accessor. |
| TORPS0004 | IDE0051 | Torpor persistence uses this mapped field through a generated accessor. |
| TORPS0005 | IDE0052 | Torpor persistence reads this mapped field through a generated accessor. |
| TORPS0006 | CS0414 | Torpor persistence reads this mapped field through a generated accessor. |

**What is suppressed.** Only a diagnostic on the name of an instance field that a mapping of the
same compilation maps, with the type the generated accessor declares: the field named by `Field`,
`Id`, `Version` or `TenantId` (on the base `DeclaredOn` names, if any), the backing field of a
`Property`, the field of a `Component` or `ComponentAsId` and the struct fields of its columns, the
field of a `ManyToOne` (of the key type with `KeyOnly`, otherwise of the assembly's reference type)
and the `IList<TChild>` field of a `OneToMany`. A hand-written field behind a property, a static
field, a field of another type and an unmapped field keep their diagnostics.

**A mapping the generator refuses suppresses nothing.** When a mapping has a blocking diagnostic,
in the mapping itself or when the mappings are resolved against each other (an unmapped or
rejected target, a missing or refused reference type, a cycle), its fields keep their warnings.
Fix the `TORPxxxx` error first.

**Same compilation only.** A suppressor sees one compilation. When the domain is a project of its
own with no Torpor reference, as in the Ordering sample, its build never sees the mappings and
nothing is suppressed there; installing the package in the domain project does not help either.
Initialize the fields explicitly, or scope a pragma or editor configuration to them. The sample's
domain project does the latter for the two warnings its fields raise:

```xml
<!-- samples/Ordering/Ordering.Domain/Ordering.Domain.csproj -->
<NoWarn>$(NoWarn);CS0649;IDE0044</NoWarn>
```

A warning promoted to an error (`TreatWarningsAsErrors`, or a severity setting) is still
suppressed; a diagnostic that is an error by nature is not. Each suppression can be disabled like
any other descriptor.
