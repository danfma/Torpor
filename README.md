# Torpor ORM

> **Status: pre-alpha.** The public API is not usable yet and will change without notice.

Torpor is an ORM for .NET designed from the ground up for **Native AOT**: no runtime reflection,
no dynamic proxies, no boxing on the hot path, and domain models that stay free of persistence
concerns (sealed entities, no `virtual`, no ORM interfaces in the domain).

It aims to bring the enterprise feature set of NHibernate (identity map, dirty checking, lazy
loading, HQL) to an architecture built entirely on Roslyn incremental source
generators and C# interceptors.

## Status

The PostgreSQL walking skeleton works end to end under Native AOT: a source-generated mapping, a
session with an identity map, get by id, insert and a flush that updates only the changed columns.
Queries beyond get-by-id, relationships, deletes and other databases are not implemented yet. See
spec §4.1 for the detailed list and
[the first benchmark report](https://github.com/danfma/Torpor/blob/main/docs/benchmarks/0001-walking-skeleton.md)
for measured numbers against EF Core, Dapper and NHibernate.

Enum columns work without a converter: an integer by default, text by name or a native PostgreSQL
enum on request, with a naming policy and the `CHECK` constraint and `CREATE TYPE` text for your
migrations (`factory.EnumDdl()`, ADR-0021). For an empty schema,
[the create script](https://github.com/danfma/Torpor/blob/main/docs/guide/migrations.md#a-create-script-for-an-empty-schema) writes the tables
too.

Every statement a session sends (transaction control and tenant route verification aside) can be
logged through `Microsoft.Extensions.Logging` (text, duration, rows, session and transaction;
parameter values masked unless you opt in), traced with one OpenTelemetry-style `Activity` per
statement and per flush, and counted with `Meter` instruments, at no cost when nothing listens
(ADR-0028, spec §4.4). Subscribe with a filter (`AddSource("Torpor")`): a listener of every source
turns tracing on.

`await factory.ValidateSchemaAsync()` compares the mappings with the database (tables, columns,
types, nullability, version columns including `xmin`, enum types and check constraints) and throws
one exception listing every mismatch; `Torpor.Hosting` can run it at startup with
`TorporOptions.ValidateSchemaOnStart` (ADR-0029, spec §4.5).

A session can also run over a connection and a transaction the application owns
(`factory.WithOptions().Connection(c).Transaction(t).OpenSession()`, ADR-0018): Torpor never commits
or disposes them, and the application flushes before its commit. See spec §4.2.

## Highlights (planned)

- Typed identity map and struct-based snapshots for allocation-free dirty checking.
- First-class value objects and strongly typed IDs (`readonly record struct OrderId(Guid Value)`).
- Hydration through `[UnsafeAccessor]`, bypassing domain setters.
- Many-to-one references whose load state is visible in the domain (`Reference<T, TId>`, declared in
  the domain's own kernel, no Torpor package in the domain), loaded by an explicit
  `session.InitializeAsync(order, OrderAssociations.Customer)` or a query's `Fetch`, never by a getter
  ([docs/references.md](docs/references.md)).
- Four query styles: intercepted fluent queries, descriptor-based criteria, compile-time validated
  HQL, and zero-boxing interpolated SQL.
- Pluggable dialects: PostgreSQL, SQL Server and SQLite.

## Requirements

.NET 10 or later.

## Documentation

The [user guide](https://github.com/danfma/Torpor/blob/main/docs/guide/README.md) shows how to set
Torpor up and use it, task by task, with code from the tested sample. See the
[architectural specification](https://github.com/danfma/Torpor/blob/main/docs/specification.md) for
the design and the [ADRs](https://github.com/danfma/Torpor/tree/main/docs/adr) for the decisions.

## Contributing

See [CONTRIBUTING.md](https://github.com/danfma/Torpor/blob/main/CONTRIBUTING.md).

## License

[MIT](https://github.com/danfma/Torpor/blob/main/LICENSE)
