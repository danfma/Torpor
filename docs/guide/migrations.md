# Migrations and the database schema

**Torpor runs no DDL.** It creates no table, column, index, enum type or constraint, and never
alters one. The schema belongs to the application and its migration tool. Torpor gives you the
text of what it can derive (the enum types and constraints) and, once #85 lands, a check that the
database matches the mappings.
<!-- pending #85: reword "once #85 lands" when it merges. -->

## What a mapping expects of a table

Write the tables to match the mappings. The defaults:

- **Column names** are the snake_case of the member name (`_placedAt` is `placed_at`), a
  component's columns are `<member>_<field>` (`total_amount`, `total_currency`), and a reference's
  foreign key is `<member>_id` (`customer_id`). `.Column(...)` overrides any of them. Torpor quotes
  every name, so case matters.
- **Nullability** follows the member: `string?` and `DateTimeOffset?` are `NULL`, `string` and
  `int` are `NOT NULL`.
- **Types** follow the type exchanged with the driver: the converter's provider type for a value
  object (`Guid` is `uuid`, `string` is `text`, `decimal` is `numeric`), `integer` for an `int`
  version, `uuid` for the tenant, `jsonb` for a document. `xmin` needs no column.
- **Enums**: `smallint`, `integer` or `bigint` for integer storage (by the enum's underlying
  type), `text` for `AsString`, the named type for `AsNativeEnum`.
- **Keys**: the primary key is the identifier's columns. Index the foreign key a collection loads
  by; Torpor uses no index itself, but every lazy load and cascade filters on it.

The sample's schema shows most of them; here are its `orders` and `order_lines` tables and their
index (the script also creates `customers` and `order_notes`, and adds `customer_id` to an older
`orders` table):

```sql
-- samples/Ordering/Ordering.Persistence/Schema/orders.postgresql.sql
CREATE TABLE IF NOT EXISTS orders (
    id uuid PRIMARY KEY,
    number text NOT NULL,
    status text NOT NULL,
    notes text NULL,
    placed_at timestamp with time zone NULL,
    version integer NOT NULL,
    total_amount numeric NOT NULL,
    total_currency text NOT NULL,
    customer_id uuid NULL REFERENCES customers (id)
);

CREATE TABLE IF NOT EXISTS order_lines (
    id uuid PRIMARY KEY,
    description text NOT NULL,
    quantity integer NOT NULL,
    order_id uuid NOT NULL REFERENCES orders (id)
);

-- The lazy load of Order.Lines and the delete and orphan cascades filter by it.
CREATE INDEX IF NOT EXISTS order_lines_order_id_idx ON order_lines (order_id);
```

The sample embeds this script and runs it at start-up, which suits a demo. In production, put the
same statements in your migrations.

Foreign keys are optional to Torpor: the flush orders its writes by the mappings' references, with
or without them.

## Enum types and check constraints

For every enum column the mappings know the accepted values, so Torpor can write the DDL that keeps
the column to them ([ADR-0021](../adr/0021-enum-mappings.md), Decision 9). It never runs it.

- `factory.EnumDdl()` returns the statements for the factory's dialect.
- `EnumDdlScript.For(catalog.EnumColumns, dialect)` returns the same without a factory, and without
  a database: register the mappings into a `MappingCatalog` and pass its `EnumColumns`.

```csharp
// tests/Torpor.Npgsql.Scenarios/Enums/EnumSchema.cs
/// <summary>The DDL the appointment mappings expose, read from a catalog with no database.</summary>
public static EnumDdlStatement[] Ddl()
{
    var catalog = new MappingCatalog();

    AppointmentMappings.AddTo(catalog);

    return [.. EnumDdlScript.For(catalog.EnumColumns, PostgreSqlDialect.Instance)];
}
```

The statements come types first, then constraints, each once, in a stable order. Each has its
`Sql`; a `CreateEnumTypeDdl` also has the `Type`, an `AddEnumConstraintDdl` the `Table` and the
`ConstraintName`:

| Storage | Statement |
|---|---|
| `AsString` | `ALTER TABLE "shop"."orders" ADD CONSTRAINT "orders_status_enum_check" CHECK ("status" IN ('Draft', 'Placed'))` |
| integer | `ALTER TABLE "orders" ADD CONSTRAINT "orders_kind_enum_check" CHECK ("kind" IN (0, 1, 2))` |
| `[Flags]` integer | `ALTER TABLE "users" ADD CONSTRAINT "users_permissions_enum_check" CHECK (("permissions" & ~7) = 0)` |
| `AsNativeEnum` | `CREATE TYPE "billing"."order_status" AS ENUM ('Draft', 'Placed')`, and no constraint |

(The statements are those `tests/Torpor.Tests/Sql/Enums/EnumDdlTests.cs` pins, which gives the
constraint names by hand. The names shown are the ones the generator gives a mapping:
`<table>_<column>_enum_check`, shortened with a hash past 63 bytes
(`src/Torpor.Generators/Mapping/Enums/EnumConstraintName.cs`).)

The scenarios apply it as a migration would:

```csharp
// tests/Torpor.Npgsql.Scenarios/Enums/EnumSchema.cs
foreach (var type in ddl.OfType<CreateEnumTypeDdl>())
{
    await Run(dataSource, type.Sql);
}
```

- The DDL creates; it does not evolve. Adding a member later is a migration of its own:
  `ALTER TYPE ... ADD VALUE` for a native enum; `DROP CONSTRAINT` then `ADD CONSTRAINT` (the name is
  `ConstraintName`) for a text or integer column.
- Npgsql learns the native types that exist when a data source first connects. Create native enum
  types before the application's data source first connects.
- A nullable enum column gets the same constraint: `CHECK` passes on NULL.

## Using a migration tool

Any tool that runs SQL (Flyway, DbUp, Liquibase, sqitch, a hand-written runner) works:

1. Write each table, column and index in a migration, as above.
2. Generate the enum DDL with `EnumDdlScript.For` from a small program or a test that references
   the mapping assembly; no database is needed. Copy the text into a migration, or have the program
   write the file.
3. When an enum gains a member, write the `ALTER TYPE` or the constraint swap by hand; regenerate
   the DDL to see the new list.
4. Run the migrations before the application starts. Keep `ValidateMappingsOnStart` on: it checks
   the mappings against the entities, not against the database. Checking the database itself is
   [schema validation](#schema-validation-pending-85), which is not on `main` yet.

## Schema validation (pending #85)

<!-- pending #85: written from ADR-0029 and specification §4.5 on branch feat/schema-validation
(baa309d), not yet on main. Verify every name below (ValidateSchemaAsync, SchemaValidationException,
SchemaMismatch, SchemaMismatchKind and its members, TorporOptions.ValidateSchemaOnStart), the sample's
Program.cs line and its orders_status_enum_check once #85 merges; then drop
"(on feat/schema-validation)" from the captions, the "(pending #85)" of the title and the note
below, and remove this comment. -->

> **Not on `main` yet.** This section describes #85, which is in review on the branch
> `feat/schema-validation`. Its snippets come from that branch and do not compile against `main`.

`factory.ValidateSchemaAsync()` compares every mapping with the database at once, like NHibernate's
`hbm2ddl validate` ([ADR-0029](../adr/0029-schema-validation.md),
[specification §4.5](../specification.md#45-schema-validation)). It throws one
`SchemaValidationException` that lists every mismatch, or returns:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs (on feat/schema-validation)
var exception = await Assert
    .That(() => Factory(schema.Provider).ValidateSchemaAsync())
    .Throws<SchemaValidationException>();

await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
await Assert.That(exception.Message).Contains("(11 mismatches)");
```

Under `TenantIsolation.Database`, validate a tenant's route; the call without a tenant is refused:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs (on feat/schema-validation)
var factory = SessionFactory.Create(
    NpgsqlProvider.Create(database.DataSource),
    SchemaValidationMappings.AddTo,
    TenantIsolation.Database(new Routes(routes))
);

await factory.ValidateSchemaAsync(good);

var exception = await Assert
    .That(() => factory.ValidateSchemaAsync(bad))
    .Throws<SchemaValidationException>();

await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
await Assert.That(() => factory.ValidateSchemaAsync()).Throws<InvalidOperationException>();
```

With `Torpor.Hosting`, `ValidateSchemaOnStart` runs it when the host starts, so a mismatch fails
start-up. It is off by default; the sample turns it on:

```csharp
// samples/Ordering/Ordering.App/Program.cs (on feat/schema-validation)
builder.Services.AddTorpor(
    services => NpgsqlProvider.Create(services.GetRequiredService<NpgsqlDataSource>()),
    catalog =>
    {
        OrderingMappings.AddTo(catalog);
        Ordering.App.TorporMappings.AddTo(catalog);
    },
    // Compares the mappings with the database when the host starts (ADR-0029); off by default.
    options => options.ValidateSchemaOnStart = true
);
```

**Compared:**

- every mapped table, a schema-qualified one in its schema, an unqualified one through the
  connection's search path, as Torpor's statements find it;
- every mapped column: its type and its nullability, both ways;
- the version column (`int4` or `int8` for a counter, the `xid` system column for `xmin`), the
  tenant column, and the key column a key-owning collection adds to its child's table;
- ADR-0021's native enum types (exactly the mapping's labels) and check constraints (present, on
  the column, listing exactly the values or labels; a flags constraint by presence only);
- columns no mapping writes that are `NOT NULL` without a default: every insert would fail.

**Types** are judged by the type exchanged with the driver: an `int` needs `int4` exactly; a
`string` takes `text`, `varchar(n)`, `bpchar`, `citext` or `name`; a `decimal` any `numeric(p, s)`;
a `DateTime` `timestamptz` or `timestamp`; a document exactly `jsonb`; a native enum its own type.
A domain type is compared through its base type. A converter's provider type the reader does not
know is not compared.

**Not compared:** indexes, foreign keys, primary and unique constraints, lengths and precision,
defaults, other check constraints, extra tables and extra optional columns.

`SchemaValidationException.Mismatches` holds each mismatch (`Kind`, `Table`, `Column`, `Entity`,
`Message`), ordered by table and column. An application that only wants to log catches the
exception and reads them. The kinds (`SchemaMismatchKind`) are `MissingTable`, `MissingColumn`,
`ColumnType`, `ColumnAllowsNull`, `ColumnRejectsNull`, `UnmappedRequiredColumn`, `MissingEnumType`,
`EnumTypeLabels`, `MissingEnumConstraint` and `EnumConstraintValues`.

The sample's first run with the option found a real mismatch: its script lacked the check
constraint `factory.EnumDdl()` gives for `Order.Status` (`orders_status_enum_check`). The script on
that branch now adds it.

- It reads `pg_catalog` through one connection of the provider's data source and sends nothing
  else. Building the factory never does it.
- Under `TenantIsolation.Database` the factory's own provider is only a template, so
  `ValidateSchemaOnStart` is refused too. Validate each route you care about with
  `ValidateSchemaAsync(tenant)`.
- Run it after the migrations, on a quiet database: a table dropped while the catalog is read can
  fail the read.
