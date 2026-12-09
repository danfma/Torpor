using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Tests.Contexts;

/// <summary>The base class of a generated context: a facade that only forwards (ADR-0023, Decision 1).</summary>
public sealed class SessionContextTests
{
    [Test]
    public async Task ANullSessionIsRefused()
    {
        await Assert.That(() => new PlainContext(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task TheSessionGivenIsTheSessionExposed()
    {
        var session = new RecordingSession();

        var context = new PlainContext(session);

        await Assert.That(context.Session).IsSameReferenceAs(session);
        await Assert.That(session.Calls).IsEmpty();
    }

    [Test]
    public async Task FlushIsForwarded()
    {
        var session = new RecordingSession();
        var context = new PlainContext(session);

        context.Flush();

        await Assert.That(string.Join(",", session.Calls)).IsEqualTo("Flush");
    }

    [Test]
    public async Task FlushAsyncIsForwardedWithItsToken()
    {
        var session = new RecordingSession();
        var context = new PlainContext(session);
        using var cancellation = new CancellationTokenSource();

        await context.FlushAsync(cancellation.Token);

        await Assert.That(string.Join(",", session.Calls)).IsEqualTo("FlushAsync");
        await Assert.That(session.Tokens[0]).IsEqualTo(cancellation.Token);
    }

    [Test]
    public async Task BeginTransactionReturnsTheSessionsTransaction()
    {
        var session = new RecordingSession();
        var context = new PlainContext(session);

        var transaction = context.BeginTransaction();

        await Assert.That(string.Join(",", session.Calls)).IsEqualTo("BeginTransaction");
        await Assert.That(transaction).IsSameReferenceAs(session.Transaction);
    }

    [Test]
    public async Task BeginTransactionAsyncReturnsTheSessionsTransactionAndPassesItsToken()
    {
        var session = new RecordingSession();
        var context = new PlainContext(session);
        using var cancellation = new CancellationTokenSource();

        var transaction = await context.BeginTransactionAsync(cancellation.Token);

        await Assert.That(string.Join(",", session.Calls)).IsEqualTo("BeginTransactionAsync");
        await Assert.That(transaction).IsSameReferenceAs(session.Transaction);
        await Assert.That(session.Tokens[0]).IsEqualTo(cancellation.Token);
    }
}
