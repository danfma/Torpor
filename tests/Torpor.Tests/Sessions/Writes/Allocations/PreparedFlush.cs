using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// A session ready for one flush, and the steps of that flush the allocation probe measures one at a
/// time. The steps call the session's own private ones (<c>[UnsafeAccessor]</c>, no reflection), in
/// the order <c>Flush</c> does, so each can be measured on a session of its own and the sum checked
/// against the real flush.
/// </summary>
internal sealed class PreparedFlush(Session session, Action addAll, int count)
{
    private readonly NoopBinder _binder = new();
    private readonly InertParameters _parameters = new();

    private PendingWrite[]? _writes;

    private PendingWrite[] Writes =>
        _writes ?? throw new InvalidOperationException("BringTo reserves the writes first.");

    public void AddAll() => addAll();

    /// <summary>The start of a flush: every tracker's <c>BeginFlush</c> and the collection cascade pass.</summary>
    public void Cascade()
    {
        Trackers(session).BeginFlush();
        CascadeCollections(session);
    }

    /// <summary>
    /// Finds every pending write with the flush cursor, without sending any. The array that holds the
    /// writes is allocated by <see cref="BringTo"/>, before the measurement.
    /// </summary>
    public void Plan()
    {
        var writes = Writes;
        var trackers = Trackers(session);
        var cursor = trackers.PendingWrites();

        trackers.VerifyOwnership();

        for (var index = 0; index < writes.Length; index++)
        {
            writes[index] = cursor.Next();
        }
    }

    /// <summary>Binds every planned write to the parameters of a command that stores nothing.</summary>
    public void Bind()
    {
        var writes = Writes;

        foreach (var write in writes)
        {
            write.Tracker.PrepareWrite(in write, _parameters, _binder);
        }
    }

    /// <summary>Takes the session, unmeasured, to the point just before the step the probe measures.</summary>
    /// <param name="stage">How far to go.</param>
    public void BringTo(Stage stage)
    {
        if (stage == Stage.Empty)
        {
            return;
        }

        AddAll();

        _writes = new PendingWrite[count];

        // The write step does its own cascade and planning: running them first would leave it nothing to send.
        if (stage == Stage.Written)
        {
            WriteAll();

            return;
        }

        if (stage >= Stage.Cascaded)
        {
            Cascade();
        }

        if (stage >= Stage.Planned)
        {
            Plan();
        }
    }

    /// <summary>
    /// Binds every planned write the way Npgsql's provider does: a real batch command per write, its
    /// parameters added by <see cref="NpgsqlParameterBinder"/>. What it allocates is Torpor's binding
    /// plus the driver's own objects, which <see cref="NpgsqlCommands"/> measures alone.
    /// </summary>
    public void BindToNpgsql()
    {
        var writes = Writes;

        foreach (var write in writes)
        {
            var command = new NpgsqlBatchCommand();

            command.CommandText = write.Tracker.PrepareWrite(
                in write,
                command.Parameters,
                NpgsqlParameterBinder.Instance
            );
        }
    }

    /// <summary>The session's own write step: cascade, plan, the execution (batch, commands, driver call).</summary>
    public void WriteAll() => WriteAll(session, intoImplicitTransaction: false);

    /// <summary>What a flush does once its writes succeeded: every tracker settles its entries.</summary>
    public void Accept() => AcceptWrites(session);

    /// <summary>The Npgsql batch commands alone, one per planned write: the floor of <see cref="BindToNpgsql"/>.</summary>
    public void NpgsqlCommands()
    {
        var writes = Writes;

        for (var index = 0; index < writes.Length; index++)
        {
            var command = new NpgsqlBatchCommand();

            command.CommandText = "WRITE";
        }
    }

    public void Flush() => session.Flush();

    public void Dispose() => session.Dispose();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackers")]
    private static extern ref EntityTrackers Trackers(Session session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "CascadeCollections")]
    private static extern void CascadeCollections(Session session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "WriteAll")]
    private static extern bool WriteAll(Session session, bool intoImplicitTransaction);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "AcceptWrites")]
    private static extern void AcceptWrites(Session session);
}
