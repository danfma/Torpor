using System;

namespace Torpor.Samples.Tests.Invoices;

/// <summary>An entity whose identifier is not its first column, so no code may assume ordinal 0.</summary>
public sealed class Invoice
{
    private string _number;
    private readonly Guid _id;
    private int _total;

    public Invoice(string number, Guid id, int total)
    {
        _number = number;
        _id = id;
        _total = total;
    }

    private Invoice() => _number = "";

    public Guid Id => _id;

    public string Number => _number;

    public int Total => _total;

    public void Renumber(string number) => _number = number;

    public void Revise(int total) => _total = total;
}
