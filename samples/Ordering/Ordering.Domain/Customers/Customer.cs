using System;
using Ordering.Domain.Kernel;

namespace Ordering.Domain.Customers;

public sealed class Customer : IIdentified<CustomerId>
{
    private readonly CustomerId _id;
    private string _name;

    // PostgreSQL's xmin, set by the database on every write (ADR-0016). The table has no version column.
    private uint _rowVersion;

    public Customer(CustomerId id, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _id = id;
        _name = name;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Customer() => _name = "";

    public CustomerId Id => _id;

    public string Name => _name;

    /// <summary>Gets the row version the database gave the last write of this customer; changes whenever the row is written.</summary>
    public uint RowVersion => _rowVersion;

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        _name = name;
    }
}
