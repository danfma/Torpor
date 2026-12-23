using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// What the flush benchmarks share: four sessions, each tracking
/// <see cref="PaymentStorage.RowsPerKind"/> payments, open for the whole run. The card sessions hold
/// cards only, the mixed ones as many cards as wires, each flat session the rows of its hierarchy's.
/// </summary>
public abstract class HierarchyFlushBenchmarks : HierarchyBenchmarks
{
    private protected ISession FlatCardSession { get; private set; } = null!;
    private protected ISession FlatMixedSession { get; private set; } = null!;
    private protected ISession CardSession { get; private set; } = null!;
    private protected ISession MixedSession { get; private set; } = null!;
    private protected IList<FlatPayment> FlatCardRows { get; private set; } = [];
    private protected IList<FlatPayment> FlatMixedRows { get; private set; } = [];
    private protected IList<CardPayment> CardRows { get; private set; } = [];
    private protected IList<Payment> MixedRows { get; private set; } = [];

    /// <summary>Loads each session's entities.</summary>
    protected override async Task PrepareArgumentsAsync()
    {
        FlatCardSession = Storage.Sessions.OpenSession();

        FlatCardRows = await FlatCardSession
            .Query<FlatPayment>()
            .Where(FlatPaymentColumns.Kind.Eq(PaymentKinds.Card))
            .ListAsync();

        CardSession = Storage.Sessions.OpenSession();
        CardRows = await CardSession.Query<CardPayment>().ListAsync();

        // Both kinds: the first cards and the first wires by reference.
        FlatMixedSession = Storage.Sessions.OpenSession();

        FlatMixedRows = await FlatMixedSession
            .Query<FlatPayment>()
            .OrderBy(FlatPaymentColumns.Reference.Asc())
            .Take(PaymentStorage.RowsPerKind)
            .ListAsync();

        MixedSession = Storage.Sessions.OpenSession();

        MixedRows = await MixedSession
            .Query<Payment>()
            .OrderBy(PaymentColumns.Reference.Asc())
            .Take(PaymentStorage.RowsPerKind)
            .ListAsync();

        Ensure(
            !FlatCardSession.IsDirty()
                && !FlatMixedSession.IsDirty()
                && !CardSession.IsDirty()
                && !MixedSession.IsDirty(),
            "clean sessions"
        );

        EnsureCount(FlatCardRows.Count, PaymentStorage.RowsPerKind);
        EnsureCount(CardRows.Count, PaymentStorage.RowsPerKind);

        EnsureCount(
            FlatMixedRows.Count(static payment => payment.Kind == PaymentKinds.Wire),
            PaymentStorage.RowsPerKind / 2
        );

        EnsureCount(MixedRows.OfType<WirePayment>().Count(), PaymentStorage.RowsPerKind / 2);
    }

    /// <summary>Disposes the sessions.</summary>
    protected override void Release()
    {
        FlatCardSession.Dispose();
        FlatMixedSession.Dispose();
        CardSession.Dispose();
        MixedSession.Dispose();
    }
}
