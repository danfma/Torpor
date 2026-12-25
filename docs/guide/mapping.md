# Mapping

A mapping says which fields of an entity are columns of which table. It is a class named
`<Entity>Mapping`, derived from `ClassMapping<TEntity>`, with one parameterless constructor made
only of mapping calls. The generator reads that constructor at build time and never runs it
([ADR-0002](../adr/0002-mapping-dsl.md)). A mapping it cannot read is a build error; the
[diagnostics reference](diagnostics-reference.md) lists each one with its fix.

Most snippets come from the Ordering sample. Where the sample has no example, the snippet comes
from a test, and the caption says so.

## The table, the identifier and plain columns

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs (first lines)
Table("orders");
Id<OrderId>("_id").ConvertedBy<OrderIdConverter, Guid>();
Property(order => order.Number).ConvertedBy<OrderNumberConverter, string>();
// Text in snake_case ("draft", "placed"), by the names the generator computes at compile time.
Field<OrderStatus>("_status").AsString(EnumNaming.SnakeCase);
Field<string?>("_notes");
Field<DateTimeOffset?>("_placedAt");
Version<int>("_version").DeclaredOn<VersionedEntity>();
```

- `Table("orders")` is one identifier, never split on a dot. Add `Schema("sales")` for a table in
  another schema; without it the connection's `search_path` finds the table.
- `Id<T>("_id")` maps the identifier field. Its type must be non-nullable and implement
  `IEquatable<T>`, because the session's identity map is keyed on it. The application assigns
  identifiers; Torpor generates none.
- `Field<T>("_name")` maps a private field by name and declared type. `Property(x => x.Name)` maps
  an auto-property through its backing field.
- `.DeclaredOn<TBase>()` maps a field declared on a base class.
- The column name defaults to the snake_case of the member name: `_placedAt` is `placed_at`,
  `CustomerID` is `customer_id`. `.Column("name")` sets another. The default is part of the schema
  contract.
- Nullability comes from the field's declared type: `string?` and `DateTimeOffset?` accept NULL,
  `string` does not. Nullable reference types must be enabled where the entity is declared
  (TORP0020).

A field name or type that does not match the entity is caught when the factory is built: the
generated `Verify()` of each mapping runs then, and the factory throws an `AggregateException` of
`MappingMismatchException`s.

## Value objects and converters

A value object stored in one column, such as a strongly typed identifier, goes through a converter.
A converter is a class with two static methods, so the compiler can inline it and nothing is boxed:

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderIdConverter.cs
public sealed class OrderIdConverter : IValueConverter<OrderId, Guid>
{
    public static Guid ToProvider(OrderId value) => value.Value;

    public static OrderId FromProvider(Guid value) => OrderId.From(value);
}
```

`.ConvertedBy<OrderIdConverter, Guid>()` names it on a non-nullable member. A converter never
receives NULL. A nullable member names it through the lifted form, which handles NULL around it:

```csharp
// tests/Torpor.Samples.Tests/Optionals/ReferenceMapping.cs (a test mapping)
Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, OrderId, Guid>();
Field<Slug?>("_slug").ConvertedBy<SlugConverter, Slug, string>();
```

A converter registered by a mapping also binds that type in native SQL and in criteria, so
`{orderId}` in a `CreateSQLQuery` hole is bound as a `Guid`.

## Components: a value object over several columns

A value object of several members is a component. It is flattened into columns of the owner's table:

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs
Component<Money>("_total", total =>
{
    total.Property(money => money.Amount);
    total.Property(money => money.Currency).ConvertedBy<CurrencyCodeConverter, string>();
});
```

The columns are `total_amount` and `total_currency`. The component type must be a struct that
implements `IEquatable<T>` (a `readonly record struct` does), and every instance field of it must be
mapped (TORP0009, TORP0016).

## Enums

An enum needs no converter ([ADR-0021](../adr/0021-enum-mappings.md)). Three storages:

```csharp
// tests/Torpor.Testing.Appointments/AppointmentMapping.cs (a test mapping with every storage)
Field<AppointmentStatus>("_status").AsString(EnumNaming.SnakeCase);
Field<AppointmentStatus?>("_previous").AsString(EnumNaming.SnakeCase);
Field<AppointmentKind>("_kind");
Field<Access>("_access");
Field<Mood>("_mood").AsNativeEnum("enum_scenarios.mood");
Field<Mood?>("_backup").AsNativeEnum("enum_scenarios.mood");
```

- **No call, or `AsInteger()`:** an integer column (`smallint`, `integer` or `bigint` by the
  underlying type). A `[Flags]` enum is always an integer.
- **`AsString(naming)`:** the member's name as text. The naming policy is `PascalCase` (the
  default), `SnakeCase`, `KebabCase`, `UpperSnakeCase` or `AsDeclared`. The default splits the name
  into words, so `HTTPError` is stored as `HttpError`; use `AsDeclared` for the exact C# name. A
  lambda gives each member its own name: `AsString(names => names.Name(Status.Draft, "d"))`.
- **`AsNativeEnum("schema.type", naming)`:** a PostgreSQL `CREATE TYPE ... AS ENUM`, bound without
  Npgsql's `MapEnum`.

Every stored name is computed by the generator at build time. Reading a value the enum does not
declare throws and names the column. Torpor creates no type and no constraint: `factory.EnumDdl()`
gives the `CREATE TYPE` and `CHECK` statements for your migrations
([migrations](migrations.md#enum-types-and-check-constraints)).

## JSON documents (`jsonb`)

A member of a class or struct type can be stored whole in one `jsonb` column with
`AsJsonb(metadata)` ([ADR-0027](../adr/0027-jsonb-columns.md)). The metadata is the System.Text.Json
source-generated `JsonTypeInfo<T>`, so serialization is AOT-safe:

```csharp
// tests/Torpor.Npgsql.Scenarios/Documents/DocumentsJsonContext.cs (a test context)
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Canvas))]
[JsonSerializable(typeof(Geometry))]
public sealed partial class DocumentsJsonContext : JsonSerializerContext;
```

```csharp
// tests/Torpor.Npgsql.Scenarios/Documents/DossierMapping.cs (a test mapping)
Table("dossiers");
Id<Guid>("<Id>k__BackingField");
Property(dossier => dossier.Title);
Property(dossier => dossier.Canvas).AsJsonb(DocumentsJsonContext.Default.Canvas);
Property(dossier => dossier.Draft).AsJsonb(DocumentsJsonContext.Default.Canvas);
Property(dossier => dossier.Bounds).AsJsonb(DocumentsJsonContext.Default.Geometry);
Property(dossier => dossier.Frame).AsJsonb(DocumentsJsonContext.Default.Geometry);
```

- A nullable member (`Canvas? Draft`) takes the metadata of the non-nullable type. SQL NULL is
  `null`; a JSON `null` in the column is refused.
- A document may be mutable. Its snapshot keeps serialized UTF-8 bytes in `JsonbSnapshot`, so an
  edit inside a loaded document is written at the next flush. That still serializes at load, dirty
  check, and write; dirty checks use a pooled per-thread writer allocating `0 B` up to 64 KiB.
- A JSON property the type does not declare is dropped when the document is written back. Keep
  such properties with `[JsonExtensionData]`.
- No `EnableDynamicJson` is needed on the data source.
- A type the driver or Torpor already binds as a value cannot be a document: a provider type
  (`string`, `Guid`, `byte[]`...), `object`, an enum, or an array or collection of a provider type
  or of its nullable (`string[]`, `List<int>`, `int?[]`). Neither can an identifier, a tenant or a
  component field, nor a member that also has `ConvertedBy` or an enum storage. Each is TORP0120.
  A reference or a version cannot be one either: `ManyToOne` and `Version` have no `AsJsonb`.
- Each `AsJsonb` column backed by a `JsonSerializerContext` emits typed nested criteria
  descriptors on `<Entity>Columns` ([ADR-0037](../adr/0037-jsonb-criteria-queries.md)), derived
  statically from `[JsonSourceGenerationOptions]`, `[JsonPropertyName]`, `[JsonIgnore]`,
  `[JsonInclude]`, `[JsonConverter]`, and `[JsonStringEnumMemberName]`:
  - Scalar leaves support `Eq`, `Ne`, `Lt`, `Le`, `Gt`, `Ge`, `In`, `IsNull`, `IsNotNull`, `Asc`,
    and `Desc` (plus `Like` on `string`). Narrow/unsigned integers widen safely (`byte`/`sbyte`/
    `short` -> `smallint`, `ushort`/`int` -> `integer`, `uint`/`long` -> `bigint`).
  - String-serialized enums emit `JsonStringEnumPath<TEntity, TEnum>` (`Eq`, `Ne`, `In`, `Like`,
    `IsNull`, `IsNotNull`, no ordering) and throw `ArgumentOutOfRangeException` for undefined
    values.
  - Objects and string-key dictionaries expose `HasKey`, `HasAnyKey`, `HasAllKeys`, and
    `ContainsJson`; string-key dictionaries with an inferable value type also expose
    `Entry(string key)` (raw wire key, allowing `""` and `"   "`, rejecting `'\0'`). String
    arrays/collections expose `HasElement`, `HasAnyElement`, and `HasAllElements`.
  - Root columns also expose `Contains(TDocument)` serialized through the same `JsonTypeInfo<T>`
    and bound as `jsonb` (no `EnableDynamicJson` or `EnableArrays` required).
  - Caveats: `WhenWritingDefault` omits default value-type values (`TORP0219`); .NET 7-digit
    fractional seconds round to PostgreSQL 6-digit microseconds on cast; `DateTime` expects UTC
    (in Npgsql 11 on a plain slim data source, `Unspecified` binds as `timestamp` without throwing
    and is coerced via the session `TimeZone` GUC — prefer `DateTimeOffset`); dirty rows with
    mismatched JSON types propagate `22P02` (and reject at `INSERT` if a cast expression index is
    present); and B-tree indexes on `::timestamptz`, `::timestamp`, `::date`, and `::interval`
    casts fail with `42P17` (use fixed-width UTC strings or an `IMMUTABLE` helper).
  - Native SQL holes continue to bind documents as `jsonb`:

```csharp
// tests/Torpor.Npgsql.Scenarios/Documents/DocumentScenarios.cs
var matches = await session
    .CreateSQLQuery(
        $"SELECT count(*) FROM dossiers WHERE id = {id} AND canvas @> {containing}"
    )
    .UniqueResult<long>(api);
```

## Many-to-one references

A many-to-one association is a field of a `Reference<T, TId>` struct that **the domain declares
itself**, so the domain references nothing of Torpor
([ADR-0022](../adr/0022-explicit-reference-state.md)). [references.md](../references.md) publishes
the type: five small files (`Reference.cs`, `Loaded.cs`, `Unloaded.cs`, `IIdentified.cs` and, on
net10.0, `UnionPolyfill.cs`), about 150 lines with comments; copy them into the domain's kernel, as the sample does in
`samples/Ordering/Ordering.Domain/Kernel`.

The mapping assembly names the type once:

```csharp
// samples/Ordering/Ordering.Persistence/ReferenceTypeDeclaration.cs
// The domain's own reference type, found by its shape (ADR-0022): the domain references nothing of Torpor.
[assembly: ReferenceType(typeof(Reference<,>))]
```

The entity holds the reference in a field:

```csharp
// samples/Ordering/Ordering.Domain/Orders/Order.cs
// Default: no customer. Torpor writes the key when it loads the order, and the loaded customer on request.
private Reference<Customer, CustomerId> _customer;

// ...
public Reference<Customer, CustomerId> Customer => _customer;

/// <summary>Gets the customer's id without loading the customer; null while no customer is set.</summary>
public CustomerId? CustomerId => _customer.HasValue ? _customer.Key : null;

// ...
public void PlaceFor(Customer customer) => _customer = customer;

/// <summary>Points at a customer by key alone, as a caller that has not loaded it does.</summary>
public void PlaceFor(CustomerId customer) => _customer = customer;

public void ClearCustomer() => _customer = default;
```

and the mapping names the field, the target and the target's identifier type:

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs
// Nullable: an order exists before it is assigned to a customer (customer_id, by convention).
ManyToOne<Customer?, CustomerId>("_customer");
```

- The foreign key column defaults to the member name with `_id` (`customer_id`); `.Column(...)`
  sets another. `Customer?` makes it nullable.
- A loaded entity holds the **key only**. Reading the reference never runs a query: `Target`
  throws when only the key is held, and `Key`, `HasValue` and `IsLoaded` never do I/O. Load the
  target with `session.InitializeAsync(order, OrderAssociations.Customer)` or a query's
  `Fetch(OrderAssociations.Customer)` ([queries](queries.md#fetch-strategies)).
- The flush inserts the target before the entity that references it, whatever order they were
  added in. A self-reference or a cycle of references cannot be ordered (TORP0031).

A member can also hold the key alone, with no reference type: `.KeyOnly()`.

```csharp
// tests/Torpor.Samples.Tests/Publishing/PublishingMappings.cs (a test mapping)
// The voucher is the key alone: no reference type, no way to initialize or fetch it.
ManyToOne<Voucher?, Guid>("_voucherId").KeyOnly().Column("voucher_id");
```

Unlike a plain `Field<Guid?>`, a key-only member is still an association: the flush orders the
target's insert first, the criteria column (`OrderColumns.CustomerId`) filters on it, and a
collection's `.Inverse(...)` may name it. It cannot be loaded with `Initialize` or `Fetch`.

## One-to-many collections

The domain declares a collection as an `IList<T>` field. Torpor replaces it with a lazy list when it
loads the owner, so the field must accept one (`readonly` is fine, `List<T>` is not):

```csharp
// samples/Ordering/Ordering.Domain/Orders/Order.cs
// Torpor swaps this list for a lazy one when the order is loaded (a readonly field is fine).
[SuppressMessage(
    "Performance",
    "CA1859:Use concrete types when possible for improved performance",
    Justification = "A mapped collection field is declared IList<T> because Torpor swaps it for a lazy list; List<T> would not accept it."
)]
private readonly IList<OrderLine> _lines = new List<OrderLine>();
```

```csharp
// samples/Ordering/Ordering.Persistence/Orders/OrderMapping.cs
// The lines belong to the order: saved with it, deleted with it, and deleted when removed from it.
OneToMany<OrderLine>("_lines")
    .Inverse("_order")
    .Cascade(Cascade.All | Cascade.DeleteOrphans)
    // Reading the lines of one listed order loads those of up to 24 others in the same statement.
    .BatchSize(25);
```

A collection must say who owns the foreign key (TORP0034):

- **`.Inverse("_order")`**: the child has a `ManyToOne` back to the owner, which owns the key
  ([ADR-0009](../adr/0009-one-to-many.md)). Set both sides in the domain, as `Order.AddLine` does:

  ```csharp
  // samples/Ordering/Ordering.Domain/Orders/Order.cs
  /// <summary>Adds a line, setting both sides: the collection and the line's own reference to the order.</summary>
  public void AddLine(OrderLine line)
  {
      _lines.Add(line);
      line.PlaceIn(this);
  }
  ```

- **`.Key("ledger_id")`**: the child has no member for its owner; the collection owns the column
  ([ADR-0019](../adr/0019-unidirectional-one-to-many.md)). It must cascade
  `Cascade.All | Cascade.DeleteOrphans`:

  ```csharp
  // tests/Torpor.Samples.Tests/Ledgers/LedgerMapping.cs (a test mapping)
  OneToMany<Posting>("_postings")
      .Key("ledger_id")
      .Cascade(Cascade.All | Cascade.DeleteOrphans)
      .BatchSize(3);
  ```

`Cascade` decides what the flush does to the members: `Persist` inserts a new member of a modified
collection, `Remove` deletes the members with their owner, `DeleteOrphans` deletes a member removed
from the collection, `All` is `Persist | Remove`. Cascades run at the flush, never at the call.

The collection loads the first time it is read, synchronously. To load it without blocking a
thread, call `session.InitializeAsync(order.Lines)` first; `LazyCollections.IsInitialized(order.Lines)`
tells whether it is loaded. Reading an unloaded collection after its session is disposed throws
`LazyInitializationException`. `BatchSize(n)` and query-level `Fetch` cut the number of statements
([queries](queries.md#fetch-strategies)).

A membership change of a versioned owner increments the owner's version
([ADR-0024](../adr/0024-owner-version-on-collection-change.md)); `.OptimisticLock(false)` on the
collection opts out ([concurrency](concurrency.md#collections-and-the-owners-version)).

## Element collections: values in a child table

A list of values (`string`, an enum, a value object) needs no entity of its own. `Bag<TElement>`
stores one row per value in a child table the owner owns, as NHibernate's `<bag>` with `<element>`
or `<composite-element>` does ([ADR-0036](../adr/0036-element-collections.md)). The field is an
`IList<TElement>`, swapped for a lazy list as an entity collection is:

```csharp
// tests/Torpor.Npgsql.Scenarios/ElementCollections/GeneratedElementCollectionFixture.cs (a test mapping)
Bag<string>("_tags")
    .Table("gen_ec_ticket_tags")
    .Key("ticket_id")
    .Element(e => e.Column("tag"))
    .BatchSize(8);
Bag<GeneratedTicketLabel>("_flags")
    .Table("gen_ec_ticket_flags")
    .Key("ticket_id")
    .Element(e => e.Column("flag").AsNativeEnum("ec_enums.gen_ticket_flag"));
Bag<GeneratedAllocation>("_allocations")
    .Table("gen_ec_ticket_allocations")
    .Key("ticket_id")
    .Component(c =>
    {
        c.Property(a => a.AccountCode).Column("account_code");
        c.Property(a => a.Amount).Column("amount");
        c.Property(a => a.Note).Column("note");
    });
```

- **`Table` and `Key` are required.** `Key` names the columns that hold the owner's key, one per
  key column, always `NOT NULL`. `Schema` is optional.
- **`Element` or `Component`, exactly one.** `Element` maps one column, whose name is required, with
  the same `ConvertedBy` and enum storages as a field. `Component` maps a value object over several
  columns; it may have nullable members, but at least one must not be.
- **Elements are immutable values**, never null (TORP0193). `Element` takes `string`, an enum or
  another type the driver binds as it is; with `ConvertedBy`, also a `readonly struct` or an
  immutable `sealed` class that implements `IEquatable<T>`. `Component` takes a `readonly struct`
  that implements it, as a `readonly record struct` does. A mutable type is refused, because an edit
  inside it would be lost (TORP0194).
- **A bag has no order and allows duplicates.** Do not rely on the order the rows come back in, and
  do not put a `UNIQUE` constraint on the key and the element columns.
- **Assigning another list replaces the rows:** the next flush deletes them and inserts the new
  ones, also when you assign back a list the owner had before. A list that was never read holds
  nothing yet: assigned back, it reads the stored rows. After the owner was evicted, cleared or
  deleted, such a list throws if you read it, and becomes an empty list if you add the owner again:
  read a list before removing its owner if its contents matter. While the owner is read-only, a flush
  refuses the change. Making the owner writable again then discards an old list you gave back, and
  the next read comes from the database; a new list you assigned is written by the next flush.

The child table has no primary key. Index its key columns, since every load and delete filters on
them:

```sql
CREATE TABLE gen_ec_ticket_allocations (
    ticket_id uuid NOT NULL REFERENCES gen_ec_tickets (id),
    account_code text NOT NULL,
    amount numeric NOT NULL,
    note text NULL
);
CREATE INDEX ON gen_ec_ticket_allocations (ticket_id);
```

**Loading** works as for an entity collection: the first read, `InitializeAsync`, `BatchSize(n)` and
`Fetch(<Entity>Associations.<Member>)` ([queries](queries.md#fetch-strategies)). `Add` to a bag
nobody read loads it first.

**A changed bag is rewritten whole.** The flush deletes the owner's rows and inserts the current
values, so changing one of 50 values sends one `DELETE` and 50 `INSERT`s, and row triggers fire for
all of them. Any mutation counts as a change, also one that is undone or sets an equal value. A bag
nobody mutated sends nothing. Deleting the owner deletes the rows without loading
them. A change increments the version of a versioned owner, unless the bag is mapped with
`.OptimisticLock(false)`.

**With column tenancy**, the child table of an owner mapped with `TenantId` needs a tenant column
too, `NOT NULL` and named as the owner's; `.TenantColumn("...")` gives it another name.

### A child table or a `jsonb` column?

`AsJsonb` stores the same list in one column of the owner ([JSON documents](#json-documents-jsonb)):

| You need | Map it as |
|---|---|
| Foreign keys, `CHECK` constraints, native enums or plain SQL joins on the values | `Bag<T>` |
| The values kept in order | `AsJsonb` |
| Large lists edited often, one value at a time | `AsJsonb`, or `OneToMany` when each value has an identity |
| The list read almost every time its owner is | `AsJsonb`: it comes in the owner's row, a bag costs one more statement |

Measured with 50 values, changing one of them took about five times as long in a bag as in a
document, and reading the owner with its values about 1.4 times. An unchanged bag costs a flush
almost nothing, while a document is serialized to be compared
([benchmark 0022](../benchmarks/0022-element-collections.md)).

## Many-to-many collections

`ManyToMany<TTarget>` maps a private `IList<TTarget>` field held through a join table that has no
columns of its own ([ADR-0035](../adr/0035-many-to-many-collections.md)). Torpor writes its join
rows at flush and loads it as it loads a `OneToMany`: on first use, in batches with `BatchSize`, with `Initialize`, with
`Get(id, association)` and with `Query().Fetch`, also in a stateless session. Owners that link the
same target hold the same instance in a session, and one instance each in a stateless session. A
tenant's owner reads and writes only the join rows of its tenant.

One side owns the join table; the other names it with `.Inverse` and writes nothing. A flush
compares the owning list with the links it was read with, by the targets' identifiers, and writes
the links that changed, one statement per link. On PostgreSQL, many links of one join table, of one
owner or of several, go as one statement over arrays: from 7 removed, and from 10 added. It needs
`EnableArrays()` on the data source ([getting started](getting-started.md#the-data-source)) and join
columns whose provider type (the .NET type sent to the driver) is `long`, `int`, `short`, `Guid`,
`string`, `decimal`, `bool` or `DateOnly`, native enums included; otherwise each link keeps its own
statement. A connection your
application supplies is first used this way by a flush with 50 such links or more. In both forms:

- an add to a list that was never loaded inserts its link without loading it, so adding a link the
  table already holds fails on the table's unique key; load the list first if it may be there;
- deleting an owner deletes all its links first, without loading them;
- a link that another transaction removed fails the flush with `StaleObjectStateException`. So
  does removing a target that was deleted earlier in the session, if the foreign key cascades: the
  session does not edit the loaded lists that held it;
- a changed list that holds one target twice, or a target deleted in the session, fails the flush
  (an unchanged list is not inspected, so deleting a target it holds is the foreign key's to refuse);
- a change to the list of a loaded, versioned owner, loaded or not, increments and checks its
  version, unless the collection says `OptimisticLock(false)`;
- `Cascade.Persist` also saves new targets; without it, a new target is linked by its identifier,
  and the database refuses it through the foreign key if it has no row.

**Replacing the list** of a loaded owner with another one deletes every link of the owner and
inserts the current ones.

> **Warning:** a replaced list loses the values the database keeps in extra columns of a join row,
> such as a column with a default or one a trigger fills. Edit the list Torpor gave instead: that
> writes only what changed.

Assigning the same list back before a flush is not a replacement, and the list of another entity is
refused. A list you had read when a flush replaced it replaces again if you assign it back. One you
had not read shows the links the database holds when you read it. Do not assign back a list that you
added to without reading it: if the list that replaced it wrote the same link, the next flush
inserts it again and the database refuses it.

A read-only owner cannot be made writable while its field holds a list that Torpor already wrapped
and whose join rows the session does not know: `SetReadOnly(owner, false)`, or a writable read that
would promote it, throws `InvalidOperationException`, and the owner stays read-only. Such a list is
one you had read before it was replaced, assigned back, or one you assigned that a flush wrapped and
then refused. Put back the list Torpor gave, the last one it read or wrote, or evict the owner and
load it again.

A plain list of your own, such as a new `List<T>`, is not refused: the owner is made writable, and the
next flush writes the list as a replacement, although you assigned it while the owner was read-only.
Nor is `null`, which stands for an empty list, so that flush deletes every link of the owner.

A read-only entity's collection is not written: a change to it fails the flush. An
`IStatelessSession` write ignores the collection, as for any collection: an insert writes no join
row, and a delete of an owner leaves the join rows to the database. Deleting an inverse side
deletes its own row only, so give the join table foreign keys that say what happens to its links.

`ValidateSchemaAsync` compares the join table of the owning side: it must exist, and hold the owner
key, the target key and the tenant column, a shared column once, each with the type of the column it
holds and each `NOT NULL`. A key or tenant column that accepts `NULL` is reported, and so is any other
column of the table that is `NOT NULL` without a default, so an application with
`ValidateSchemaOnStart` does not start on such a table. It does not compare its primary key or foreign
keys. The
[create script](migrations.md#a-create-script-for-an-empty-schema) writes the table with both, and with an
index on the columns of the foreign key to the target.

## Hierarchies: one table for a class and its subclasses

A class and the classes derived from it share one table, and a discriminator column says which
class each row is ([ADR-0034](../adr/0034-table-per-hierarchy-inheritance.md)). This is NHibernate's
table per class hierarchy. The snippets of this section are compiled by a test.

```csharp
// The entities
public sealed class Terminal
{
    private Guid _id;
    private IList<CardPayment> _payments = [];
}

public abstract class Payment
{
    private Guid _id;
    private decimal _amount;
}

public sealed class CardPayment : Payment
{
    private string _lastDigits = "";
    private Reference<Terminal, Guid> _terminal;
    private IList<string> _tags = [];
}

public sealed class WirePayment : Payment
{
    private string _iban = "";
}
```

The root is a `ClassMapping<T>` that names the table, the identifier and the discriminator. Each
subclass is a `SubclassMapping<T>` that names its discriminator value and only what it adds:

```csharp
// The mappings
public sealed class TerminalMapping : ClassMapping<Terminal>
{
    public TerminalMapping()
    {
        Table("terminals");
        Id<Guid>("_id");
        OneToMany<CardPayment>("_payments").Inverse("_terminal");
    }
}

public sealed class PaymentMapping : ClassMapping<Payment>
{
    public PaymentMapping()
    {
        Table("payments");
        Id<Guid>("_id");
        Discriminator<string>("kind");
        Field<decimal>("_amount");
    }
}

public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
{
    public CardPaymentMapping()
    {
        DiscriminatorValue("card");
        Field<string>("_lastDigits");
        ManyToOne<Terminal, Guid>("_terminal");
        Bag<string>("_tags")
            .Table("card_payment_tags")
            .Key("payment_id")
            .Element(e => e.Column("tag"));
    }
}

public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
{
    public WirePaymentMapping()
    {
        DiscriminatorValue("wire");
        Field<string>("_iban");
    }
}
```

- **The discriminator** is a column no field maps. Every concrete class has its own
  `DiscriminatorValue`, a concrete root included; an abstract class has none.
- **The columns of a subclass must accept NULL** in the table, also when the field is not nullable,
  because the rows of the other classes leave them empty.
- **A subclass maps no column of the root**, so a composite reference that shares a column with the
  root's key is declared on the root (TORP0158).
- **Associations and bags** may be declared on the root or on a subclass, and may point to either.
  A subclass has those of the classes above it too.
- **The names `<Subclass>Columns` and `<Subclass>Associations` are reserved** in the namespace of the
  mapping, the second when the class declares or inherits an association (TORP0012). Here they are
  `CardPaymentColumns` and `CardPaymentAssociations`
  ([queries](queries.md#fetch-strategies)).
- **A session context takes the root and each subclass as an `[Aggregate]`**, with a repository of
  its own over one identity map ([queries](queries.md#repositories-and-signature-queries)). An
  abstract subclass with no concrete type below it is the exception (`TORP0073`, beside
  [`TORP0168`](diagnostics-reference.md#torp0168-abstract-subclass-with-no-concrete-type-below-it)).
- **Many-to-many takes a hierarchy on either side.** A root declares it for every row, and a root
  or one of its classes is a target; the select of a subclass target narrows to its rows. A
  subclass declares none, so a many-to-many that targets a subclass cannot have an inverse side
  (`TORP0177`).

## Composite keys

A composite primary key is one value object, a `readonly record struct`
([ADR-0026](../adr/0026-composite-keys.md)):

```csharp
// tests/Torpor.Testing.Publishing/Classes/ClassGroupKey.cs (a test domain)
/// <summary>The tenant-first composite key of a class group (ADR-0026): the tenant and a client-assigned id.</summary>
public readonly record struct ClassGroupKey(Guid TenantId, Guid Id);
```

`ComponentAsId` maps it, one column per leaf, in the order the key's columns take everywhere:

```csharp
// tests/Torpor.Npgsql.Scenarios/CompositeKeys/ClassMappings.cs (test mappings)
public sealed class ClassGroupMapping : ClassMapping<ClassGroup>
{
    public ClassGroupMapping()
    {
        Schema("campus");
        Table("class_groups");

        ComponentAsId<ClassGroupKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_name");
        Version<uint>("_version").Column("xmin").Generated(VersionGeneration.Always);

        OneToMany<Seat>("_seats")
            .Inverse("_classGroup")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(5);

        OneToMany<StaffLink>("_staff")
            .Key("tenant_id", "class_group_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(5);
    }
}
```

A reference to a composite-key entity names one column per leaf with `.Columns(...)`:

```csharp
// tests/Torpor.Npgsql.Scenarios/CompositeKeys/ClassMappings.cs
ManyToOne<ClassGroup, ClassGroupKey>("_classGroup")
    .Columns("tenant_id", "class_group_id")
    .KeyOnly();
ManyToOne<Subject?, SubjectKey>("_subject").Columns("tenant_id", "subject_code").KeyOnly();
```

- Here `tenant_id` is also a leaf of the seat's own key. A column may be shared that way only with
  a leaf of the entity's key, which never changes while the entity is tracked (TORP0117). The flush
  writes it once, and refuses a reference whose shared leaf holds another value than the key's.
- Full `Reference<T, TId>` members (including optional `ManyToOne<T?, TId>(...)` mappings, whose
  field stays `Reference<T, TId>`) to composite-key entities work with `Initialize`,
  `InitializeAsync`, `ICriteria<T>.Fetch`, `Get(id, association)`, `GetAsync(id, association)`, and
  `IStatelessSession.Query<T>().Fetch`, including shared key leaves, converted leaves, and
  native-enum leaves (two or more distinct keys use `unnest` arrays, so
  `NpgsqlSlimDataSourceBuilder` needs `EnableArrays()`).
- `Get<ClassGroup, ClassGroupKey>(key)` works as for any key. Criteria get a generated
  `ClassGroupColumns.IdEq(key)` ([queries](queries.md#criteria)).

## Versions and tenants

`Version<T>(...)` accepts `int`, `long`, `uint` (`xmin`), their nullable counterparts, or a struct
value object mapped with `.ConvertedBy<TConverter, TProvider>()` (or the lifted three-argument form
`.ConvertedBy<TConverter, TDomain, TProvider>()` for `TDomain?`, as on a field); see
[concurrency](concurrency.md) and [ADR-0030](../adr/0030-converted-versions.md). `TenantId(...)` is
covered in [multi-tenancy](multi-tenancy.md).

## Immutable entities (`Mutable(false)`)

An entity whose rows the application inserts and deletes but never changes (an audit log, an
append-only ledger, a table another system feeds) is mapped `Mutable(false)`
([ADR-0032](../adr/0032-read-only-entities.md), Decision 7). The name is NHibernate
mapping-by-code's:

```csharp
// tests/Torpor.Npgsql.Scenarios/ReadOnly/BulletinMapping.cs
Table("bulletins");
Mutable(false);
Id<Guid>("_id");
Field<string>("_text");
Version<int>("_version");
```

- **Every instance is read-only** ([sessions](sessions.md#read-only-entities)): one loaded by any
  query, whatever `DefaultReadOnly` or the query says, and one added, from its `Add` on. A change
  made to it in memory is never written, and `IsDirty()` answers `false` for it.
- **`Add` and `Delete` work** as for any entity: the `INSERT` is written from the instance, and a
  versioned `DELETE` checks the version it was read with.
- **It never becomes writable.** No query promotes it, `session.SetReadOnly(entity, false)` throws
  `InvalidOperationException`, and so does `Lock(entity, LockMode.Force)`, which would update its
  version; the row locks are allowed. A native `ExecuteUpdate` is the way to change its row.
- **Its collections change only before its insert.** A membership change of a loaded instance's
  collection is refused at the flush, so a collection that cascades `DeleteOrphans` on such an
  owner can never delete one: TORP0136 warns.
- **It costs no snapshot.** The generated snapshot struct is empty, `Capture` and `Changes` do
  nothing, the update statement is never rendered, and the type never allocates its snapshot
  array.
- `Mutable(true)` is the default and the same as no call. Call it at most once, with a literal or
  a constant (TORP0135).
