using System;
using System.Collections.Generic;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Collections.Elements;

/// <summary>
/// One invoice with <see cref="Elements"/> allocations, in a child table or in a <c>jsonb</c> column
/// (ADR-0036, Slice 5): reading it whole, and changing one allocation. The edit includes the read,
/// so the write alone is the difference between the two. Every operation opens a session and takes
/// the next invoice, which spreads the dead rows an edit leaves.
/// </summary>
[MemoryDiagnoser]
public class ElementCollectionEditBenchmarks
{
    private InvoiceStorage _storage = null!;
    private int _operation;

    /// <summary>Gets or sets the number of allocations per invoice.</summary>
    [Params(10, 50)]
    public int Elements { get; set; }

    /// <summary>Seeds the tables and checks that both edits reach the database.</summary>
    [GlobalSetup]
    public void Prepare()
    {
        _storage = InvoiceStorage.Create(Elements);

        VerifyEdits();
    }

    /// <summary>Closes the data source.</summary>
    [GlobalCleanup]
    public void Close() => _storage.Dispose();

    /// <summary>Reads an invoice and its bag: two statements.</summary>
    [Benchmark]
    public int ReadBag()
    {
        using var session = _storage.Sessions.OpenSession();

        return LoadBag(session, IdOf(NextOperation())).Allocations.Count;
    }

    /// <summary>Reads an invoice and its document: one statement.</summary>
    [Benchmark]
    public int ReadDocument()
    {
        using var session = _storage.Sessions.OpenSession();

        return LoadDocument(session, IdOf(NextOperation())).Allocations.Count;
    }

    /// <summary>Changes one allocation of a bag: the version guard, one DELETE and an INSERT per allocation.</summary>
    [Benchmark]
    public void EditBag() => EditBag(NextOperation());

    /// <summary>Changes one allocation of a document: one UPDATE of the version and the column.</summary>
    [Benchmark]
    public void EditDocument() => EditDocument(NextOperation());

    private void EditBag(int operation)
    {
        using var session = _storage.Sessions.OpenSession();

        Change(LoadBag(session, IdOf(operation)).Allocations, CentsOf(operation));
        session.Flush();
    }

    private void EditDocument(int operation)
    {
        using var session = _storage.Sessions.OpenSession();

        Change(LoadDocument(session, IdOf(operation)).Allocations, CentsOf(operation));
        session.Flush();
    }

    private int NextOperation() => ++_operation;

    private Guid IdOf(int operation) => _storage.Ids[operation % InvoiceStorage.InvoiceCount];

    private void VerifyEdits()
    {
        var operation = NextOperation();

        EditBag(operation);
        EditDocument(operation);

        using var session = _storage.Sessions.OpenSession();

        var bag = LoadBag(session, IdOf(operation));
        var document = LoadDocument(session, IdOf(operation));

        EnsureEdited(bag.Version, bag.Allocations, CentsOf(operation));
        EnsureEdited(document.Version, document.Allocations, CentsOf(operation));
    }

    private void EnsureEdited(int version, IList<Allocation> allocations, int cents)
    {
        var edited = allocations.Count(allocation => allocation.Cents == cents);

        if (version != 2 || allocations.Count != Elements || edited != 1)
        {
            throw new InvalidOperationException(
                $"The edit stored version {version}, {allocations.Count} allocations, {edited} changed."
            );
        }
    }

    // Negative, so it never equals a seeded amount and every edit is a change.
    private static int CentsOf(int operation) => -operation;

    private static BagInvoice LoadBag(ISession session, Guid id) =>
        session.Get<BagInvoice, Guid>(id, BagInvoiceAssociations.Allocations)
        ?? throw new InvalidOperationException($"Bag invoice {id} is missing.");

    private static DocumentInvoice LoadDocument(ISession session, Guid id) =>
        session.Get<DocumentInvoice, Guid>(id)
        ?? throw new InvalidOperationException($"Document invoice {id} is missing.");

    private static void Change(IList<Allocation> allocations, int cents) =>
        allocations[0] = allocations[0] with { Cents = cents };
}
