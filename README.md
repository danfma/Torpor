# Torpor ORM

> **Status: pre-alpha.** The public API is not usable yet and will change without notice.

Torpor is an ORM for .NET designed from the ground up for **Native AOT**: no runtime reflection,
no dynamic proxies, no boxing on the hot path, and domain models that stay free of persistence
concerns (sealed entities, no `virtual`, no ORM interfaces in the domain).

It aims to bring the enterprise feature set of NHibernate (identity map, dirty checking, lazy
loading, second-level cache, HQL) to an architecture built entirely on Roslyn incremental source
generators and C# interceptors.

## Highlights (planned)

- Typed identity map and struct-based snapshots for allocation-free dirty checking.
- First-class value objects and strongly typed IDs (`readonly record struct OrderId(Guid Value)`).
- Hydration through `[UnsafeAccessor]`, bypassing domain setters.
- Four query styles: intercepted fluent queries, descriptor-based criteria, compile-time validated
  HQL, and zero-boxing interpolated SQL.
- Pluggable dialects: PostgreSQL, SQL Server and SQLite.

## Requirements

.NET 10 or later.

## Documentation

See the [architectural specification](https://github.com/danfma/Torpor/blob/main/docs/specification.md).

## Contributing

See [CONTRIBUTING.md](https://github.com/danfma/Torpor/blob/main/CONTRIBUTING.md).

## License

[MIT](https://github.com/danfma/Torpor/blob/main/LICENSE)
