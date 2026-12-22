using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Collections.Elements;

/// <summary>
/// The flush of a session that holds <see cref="Owners"/> loaded, unchanged invoices (ADR-0036,
/// Slice 5): with no collection, with an element collection nobody read, with one already read, and
/// with the same values in a <c>jsonb</c> column. No command is sent.
/// </summary>
[MemoryDiagnoser]
public class ElementCollectionCleanFlushBenchmarks
{
    private const int ElementsPerInvoice = 10;

    private InvoiceStorage _storage = null!;
    private ISession _session = null!;

    /// <summary>Gets or sets the number of loaded invoices.</summary>
    [Params(1, 100)]
    public int Owners { get; set; }

    /// <summary>Loads invoices without a collection.</summary>
    [GlobalSetup(Target = nameof(WithoutCollection))]
    public void LoadPlain()
    {
        Open();

        EnsureLoaded(
            _session
                .Query<PlainInvoice>()
                .Where(PlainInvoiceColumns.Id.In(SelectedIds()))
                .List()
                .Count
        );
    }

    /// <summary>Loads invoices and leaves their bags unread.</summary>
    [GlobalSetup(Target = nameof(WithUnreadBag))]
    public void LoadUnreadBags()
    {
        Open();

        var invoices = _session
            .Query<BagInvoice>()
            .Where(BagInvoiceColumns.Id.In(SelectedIds()))
            .List();

        EnsureLoaded(invoices.Count);
        EnsureBags(invoices.All(static invoice => !IsRead(invoice)), "unread");
    }

    /// <summary>Loads invoices together with their bags.</summary>
    [GlobalSetup(Target = nameof(WithReadBag))]
    public void LoadReadBags()
    {
        Open();

        var invoices = _session
            .Query<BagInvoice>()
            .Where(BagInvoiceColumns.Id.In(SelectedIds()))
            .Fetch(BagInvoiceAssociations.Allocations)
            .List();

        EnsureLoaded(invoices.Count);
        EnsureBags(
            invoices.All(static invoice =>
                IsRead(invoice) && invoice.Allocations.Count == ElementsPerInvoice
            ),
            "read"
        );
    }

    /// <summary>Loads invoices with their allocations in a document.</summary>
    [GlobalSetup(Target = nameof(WithDocument))]
    public void LoadDocuments()
    {
        Open();

        EnsureLoaded(
            _session
                .Query<DocumentInvoice>()
                .Where(DocumentInvoiceColumns.Id.In(SelectedIds()))
                .List()
                .Count
        );
    }

    /// <summary>Closes the session and the data source.</summary>
    [GlobalCleanup]
    public void Close()
    {
        _session.Dispose();
        _storage.Dispose();
    }

    /// <summary>Flushes invoices that own no collection.</summary>
    [Benchmark(Baseline = true)]
    public void WithoutCollection() => _session.Flush();

    /// <summary>Flushes invoices whose bags were never read.</summary>
    [Benchmark]
    public void WithUnreadBag() => _session.Flush();

    /// <summary>Flushes invoices whose bags were read and not changed.</summary>
    [Benchmark]
    public void WithReadBag() => _session.Flush();

    /// <summary>Flushes invoices whose allocations are a document, serialized to be compared.</summary>
    [Benchmark]
    public void WithDocument() => _session.Flush();

    private void Open()
    {
        _storage = InvoiceStorage.Create(ElementsPerInvoice);
        _session = _storage.Sessions.OpenSession();
    }

    private Guid[] SelectedIds() => _storage.Ids[..Owners];

    private void EnsureLoaded(int count)
    {
        if (count != Owners || _session.IsDirty())
        {
            throw new InvalidOperationException(
                $"Expected {Owners} clean invoices, loaded {count}."
            );
        }
    }

    private static bool IsRead(BagInvoice invoice) =>
        LazyCollections.IsInitialized(invoice.Allocations);

    // The two bag cases measure almost the same time, so a wrong state would not show in the numbers.
    private static void EnsureBags(bool allMatch, string state)
    {
        if (!allMatch)
        {
            throw new InvalidOperationException($"Expected every bag to be {state}.");
        }
    }
}
