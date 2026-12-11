# Migrations and the database schema

**Torpor runs no DDL.** It creates no table, column, index, enum type or constraint, and never
alters one. The schema belongs to the application and its migration tool. Torpor gives you the
text of what it can derive (the enum types and constraints) and, once #85 lands, a check that the
database matches the mappings.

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

The sample's schema shows all of them for its three tables:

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
| `AsString` | `ALTER TABLE "shop"."orders" ADD CONSTRAINT "orders_status_check" CHECK ("status" IN ('Draft', 'Placed'))` |
| integer | `ALTER TABLE "orders" ADD CONSTRAINT "orders_kind_check" CHECK ("kind" IN (0, 1, 2))` |
| `[Flags]` integer | `ALTER TABLE "users" ADD CONSTRAINT "users_permissions_check" CHECK (("permissions" & ~7) = 0)` |
| `AsNativeEnum` | `CREATE TYPE "billing"."order_status" AS ENUM ('Draft', 'Placed')`, and no constraint |

(The texts are those `tests/Torpor.Tests/Sql/Enums/EnumDdlTests.cs` pins; a generated constraint is
named `<table>_<column>_enum_check`, shortened with a hash past 63 bytes.)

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
   the mappings against the entities, not against the database.
