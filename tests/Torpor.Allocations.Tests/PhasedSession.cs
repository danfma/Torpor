using System;
using System.Runtime.CompilerServices;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// A prepared session whose flush the explicit report takes apart. The steps call the session's own
/// private ones (<c>[UnsafeAccessor]</c>, no reflection), in the order <c>Flush</c> does, so each can
/// be measured on a session of its own. Only the report uses it: a rename of a private member breaks
/// the report at run time, never the pinned tests, which stay on the public seams.
/// </summary>
internal sealed class PhasedSession(PreparedSession prepared) : IDisposable
{
    private readonly Session _session =
        prepared.Session as Session
        ?? throw new ArgumentException("The report needs the session SessionFactory opens.");

    private readonly NoopBinder _binder = new();
    private readonly InertParameters _parameters = new();

    private PendingWrite[]? _writes;

    private PendingWrite[] Writes =>
        _writes ?? throw new InvalidOperationException("BringTo reserves the writes first.");

    public void AddAll() => prepared.AddAll();

    /// <summary>The start of a flush: every tracker's <c>BeginFlush</c> and the collection cascade pass.</summary>
    public void Cascade()
    {
        Trackers(_session).BeginFlush();
        CascadeCollections(_session);
    }

    /// <summary>
    /// Finds every pending write with the flush cursor, without sending any. The array that holds the
    /// writes is allocated by <see cref="BringTo"/>, before the measurement.
    /// </summary>
    public void Plan()
    {
        var writes = Writes;
        var trackers = Trackers(_session);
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
        foreach (var write in Writes)
        {
            write.Source.PrepareWrite(in write, _parameters, _binder);
        }
    }

    /// <summary>
    /// Binds every planned write the way Npgsql's provider does: a real batch command per write, its
    /// parameters added by <see cref="NpgsqlParameterBinder"/>. What it allocates is Torpor's binding
    /// plus the driver's own objects, which <see cref="NpgsqlCommands"/> measures alone.
    /// </summary>
    public void BindToNpgsql()
    {
        foreach (var write in Writes)
        {
            var command = new NpgsqlBatchCommand();

            command.CommandText = write.Source.PrepareWrite(
                in write,
                command.Parameters,
                NpgsqlParameterBinder.Instance
            );
        }
    }

    /// <summary>The Npgsql batch commands alone, one per planned write: the floor of <see cref="BindToNpgsql"/>.</summary>
    public void NpgsqlCommands()
    {
        for (var index = 0; index < Writes.Length; index++)
        {
            var command = new NpgsqlBatchCommand();

            command.CommandText = "WRITE";
        }
    }

    /// <summary>The session's own write step: cascade, plan, the execution (batch, commands, driver call).</summary>
    public void WriteAll() => WriteAll(_session, intoImplicitTransaction: false);

    /// <summary>What a flush does once its writes succeeded: every tracker settles its entries.</summary>
    public void Accept() => AcceptWrites(_session);

    public void Flush() => prepared.Flush();

    /// <summary>Takes the session, unmeasured, to the point just before the step the report measures.</summary>
    /// <param name="stage">How far to go.</param>
    public void BringTo(Stage stage)
    {
        if (stage == Stage.Empty)
        {
            return;
        }

        AddAll();

        _writes = new PendingWrite[prepared.Count];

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

    public void Dispose() => prepared.Dispose();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackers")]
    private static extern ref EntityTrackers Trackers(Session session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "CascadeCollections")]
    private static extern void CascadeCollections(Session session);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "WriteAll")]
    private static extern bool WriteAll(Session session, bool intoImplicitTransaction);

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "AcceptWrites")]
    private static extern void AcceptWrites(Session session);
}
