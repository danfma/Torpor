# Migrations and the database schema

**Torpor runs no DDL.** It creates no table, column, index, enum type or constraint, and never
alters one. The schema belongs to the application and its migration tool. Torpor gives you the
text of what it can derive (a [create script](#a-create-script-for-an-empty-schema), and the enum
types and constraints on their own) and a check that the database matches the mappings.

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
  by; Torpor uses no index itself, but every lazy load and cascade filters on it. The table of an
  [element collection](mapping.md#element-collections-values-in-a-child-table) has no primary key.

The sample's schema shows most of them; here are its `orders` and `order_lines` tables and their
index (the script also creates `customers` and `order_notes`, adds `customer_id` to an older
`orders` table, and adds the enum check constraint of `Order.Status`):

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

-- ...
-- The lazy load of Order.Lines and the delete and orphan cascades filter by it.
CREATE INDEX IF NOT EXISTS order_lines_order_id_idx ON order_lines (order_id);
```

The sample embeds this script and runs it at start-up, which suits a demo. In production, put the
same statements in your migrations.

Foreign keys are optional to Torpor: the flush orders its writes by the mappings' references, with
or without them.

## A create script for an empty schema

`factory.GenerateSchemaCreationScript()`, NHibernate's name, returns the script that creates what
the mappings need in an empty schema
([ADR-0040](../adr/0040-schema-ddl-generation.md)): schemas, native enum types, tables with their
primary keys, enum check constraints, foreign keys and the indexes of collection keys. It opens no
connection, and Torpor runs none of it. `ToString()` is the whole text, the same on every run and
machine; `Statements` lists it statement by statement.

```csharp
if (args is ["schema"])
{
    Console.Write(factory.GenerateSchemaCreationScript());
    return;
}
```

- It says only what the mappings say: `text` and `numeric` without a limit, no unique constraint,
  default or query index. Add those to your copy.
- It uses plain `CREATE TABLE`, so it stops on a database that already has a table. It does not
  change an existing schema.
- What it cannot say it refuses, with one `InvalidOperationException` that lists every problem. A
  many-to-many collection is refused for now, because its join table is not created yet: map the
  join table as an entity instead, as [the mapping guide](mapping.md) describes.
- A class hierarchy gets one table. The discriminator is `NOT NULL`, the columns of subtypes are
  nullable, and the table holds the foreign keys and indexes of every type. A reference to a subtype
  is a foreign key to that table, so the database does not check the type of the row. An entity that
  shares the table without mapping the discriminator is refused, because it could not insert a row.
- A name without a schema that PostgreSQL reads as one of its own is refused: a native enum named
  like a built-in type (`date`, `circle`, `money`, and `serial`, which would become an integer column), or a type or table whose name starts with `pg_`.
  Give it a schema, as in `AsNativeEnum("public.circle")`. A schema whose name starts with `pg_`, or is
  `information_schema`, is refused too.
- Two entities that share a table and do not map the same columns still get one table. A required
  column that only one of them maps is `NOT NULL`, so an insert through the other fails with `23502`
  until you give the column a default. Validation does not report it.
- It creates the native enum types that the mappings register, and no other type. One column of an
  extension type or a domain refuses the whole script. Generate it from a factory without that
  mapping and the mappings that reference it, and write their tables by hand.
- With a schema per tenant the names are unqualified: set `search_path` before running it.
- A table mapped without a schema and one of the same name mapped in `public` are taken as two
  tables, though a default `search_path` makes them one. Name the schema the same way everywhere.

## Enum types and check constraints

For every enum column the mappings know the accepted values, so Torpor can write the DDL that keeps
the column to them ([ADR-0021](../adr/0021-enum-mappings.md), Decision 9). It never runs it.

- `factory.EnumDdl()` returns the statements for the factory's dialect. The types come first, those
  without a schema before the others, then by schema and name; the check constraints follow.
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
(`src/Shared/DerivedIdentifier.cs`).)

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
   the mappings against the entities, not against the database; [schema validation](#schema-validation)
   checks the database, and must run after the migrations have finished.


## Schema validation

`factory.ValidateSchemaAsync()` compares every mapping with the database at once, like NHibernate's
`hbm2ddl validate` ([ADR-0029](../adr/0029-schema-validation.md),
[specification §4.5](../specification.md#45-schema-validation)). It returns when everything
matches, and otherwise throws one `SchemaValidationException` that lists every mismatch:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs
var exception = await Assert
    .That(() => Factory(schema.Provider).ValidateSchemaAsync())
    .Throws<SchemaValidationException>();

await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
await Assert.That(exception.Message).Contains("(13 mismatches)");
```

Under `TenantIsolation.Database` the factory's own provider is only the template: validate each
route with `ValidateSchemaAsync(tenant)`. The call without a tenant is refused:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs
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

### At start-up

With `Torpor.Hosting`, `TorporOptions.ValidateSchemaOnStart` runs it when the host starts, so a
mismatch fails start-up. It is off by default; the sample turns it on:

```csharp
// samples/Ordering/Ordering.App/Program.cs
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

- **Migrate first.** The check runs in the `StartingAsync` of a lifecycle service, which, with the
  default sequential start, runs before any hosted service's `StartAsync`. Run the migrations
  before the host starts (the sample runs its script after `Build()` and before `RunAsync()`), or
  in an `IHostedLifecycleService.StartingAsync` registered before `AddTorpor`. Migrations in an
  ordinary hosted service run too late: start-up fails.
- With database routing (`TenantIsolation.Database` or `TenantConnectionProvider`), `AddTorpor`
  refuses the option with an `ArgumentException`: start-up cannot know which routes to validate.
- With the option off, nothing is sent to the database at start-up.

### What is compared

- every mapped table: a schema-qualified one in its schema, an unqualified one through the
  connection's search path, as Torpor's statements find it;
- every mapped column: its type and its nullability, both ways;
- the version column (`int4` or `int8` for a counter, the `xid` system column for `xmin`), the
  tenant column, and the key column a key-owning collection adds to its child's table (by type).
  When the collection's members are a subtype of a hierarchy, only the rows of that subtype write
  the column, so it has to be nullable or have a default. This is deliberately so even if every
  concrete type of the hierarchy is under that subtype;
- every element collection's table: its key, tenant and element columns, the key and tenant ones
  `NOT NULL`;
- ADR-0021's native enum types (exactly the mapping's labels) and check constraints (present, on
  the column, listing exactly the values or labels; a flags constraint by presence only);
- columns no mapping writes that are `NOT NULL` without a default: every insert would fail.

**Types** are judged by the type exchanged with the driver: an `int` needs `int4` exactly; a
`string` takes `text`, `varchar(n)`, `bpchar`, `citext` or `name`; a `decimal` any `numeric(p, s)`;
a `uint` an `xid` only (Torpor binds it as `xid`, which an `oid` or `cid` column refuses); a
document exactly `jsonb`; a native enum its own type. A converter's provider type the reader does
not know is not compared.

- **A domain** is compared through its final base type, following nested domains, and the
  domains' `NOT NULL` and `DEFAULT` count as the column's.
- **Nullability and enum check constraints** are compared on tables (and partitioned tables) only:
  PostgreSQL reports the columns of views as nullable, and does not enforce the `NOT NULL` of a
  foreign table.
- **`DateTime` accepts `timestamp` and `timestamptz`.** That tolerance has a cost: Npgsql sends a
  UTC `DateTime` as `timestamptz`, and a `timestamp` column converts it through the session's
  `TimeZone`, so the stored value shifts unless that time zone is UTC. Prefer `timestamptz`.

**Not compared:** indexes, foreign keys, primary and unique constraints, lengths and precision,
defaults (except for the required-column rule), other check constraints, extra tables and extra
optional columns.

### Reading the result

`SchemaValidationException.Mismatches` holds each mismatch (`Kind`, `Table`, `Column`, `Entity`,
`Message`), ordered by table and column. An application that only wants to log catches the
exception and reads them. The kinds (`SchemaMismatchKind`) are `MissingTable`, `MissingColumn`,
`ColumnType`, `ColumnAllowsNull`, `ColumnRejectsNull`, `UnmappedRequiredColumn`, `MissingEnumType`,
`EnumTypeLabels`, `MissingEnumConstraint` and `EnumConstraintValues`.

- It reads `pg_catalog` through one connection of the provider's data source and sends nothing
  else. Building the factory never does it. `NpgsqlProvider.Create` sets the reader
  (`PostgreSqlSchemaReader`).
- Run it on a quiet database: a table dropped while the catalog is read can fail the read.
- The sample's first run with the option found a real mismatch: its script lacked the check
  constraint `factory.EnumDdl()` gives for `Order.Status` (`orders_status_enum_check`). The script
  now adds it.
