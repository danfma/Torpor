using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sql;
using BoardContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Npgsql.Scenarios.RowVersions.BoardPersistence,
    Torpor.Testing.Publishing.RowVersions.Board,
    System.Guid,
    Torpor.Npgsql.Scenarios.RowVersions.BoardSnapshot
>;
using LabelContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Labels.LabelPersistence,
    Torpor.Samples.Tests.Labels.Label,
    System.Guid,
    Torpor.Samples.Tests.Labels.LabelSnapshot
>;
using OrderContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Ordering.Persistence.Orders.OrderPersistence,
    Ordering.Domain.Orders.Order,
    Ordering.Domain.Orders.OrderId,
    Ordering.Persistence.Orders.OrderSnapshot
>;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// <c>BindUpdate</c> of generated persistence under <see cref="VersionWrite"/> (ADR-0024): an empty set
/// writes the version alone, and an update after the version was written binds no version. The order
/// has a counter, a board has <c>xmin</c>, a label has no version.
/// </summary>
public sealed class VersionWriteBindingTests
{
    private const uint BoardVersion = 4_000_000_000;

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task ACounterBindsTheNextVersionTheKeyAndTheCurrentOneForAnEmptySet()
    {
        var binder = new RecordingBinder();

        OrderContract.BindUpdate(Loaded(), default, VersionWrite.Checked, binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"Int32:4 | Guid:{Id} | Int32:3");
    }

    [Test]
    public async Task ACounterBindsNoVersionWhenItWasAlreadyWritten()
    {
        var binder = new RecordingBinder();

        OrderContract.BindUpdate(
            Loaded(),
            default(ColumnSet).With(2),
            VersionWrite.AlreadyWritten,
            binder.Sink()
        );

        await Assert.That(binder.ToString()).IsEqualTo($"String:draft | Guid:{Id}");
    }

    [Test]
    public async Task ACounterStillBindsItsVersionAroundTheKeyWhenItIsChecked()
    {
        var binder = new RecordingBinder();

        OrderContract.BindUpdate(
            Loaded(),
            default(ColumnSet).With(2),
            VersionWrite.Checked,
            binder.Sink()
        );

        await Assert
            .That(binder.ToString())
            .IsEqualTo($"String:draft | Int32:4 | Guid:{Id} | Int32:3");
    }

    [Test]
    public async Task AGeneratedVersionBindsTheKeyAndTheInt4VersionForAnEmptySet()
    {
        var binder = new RecordingBinder();

        BoardContract.BindUpdate(Board(), default, VersionWrite.Checked, binder.Sink());

        await Assert
            .That(binder.ToString())
            .IsEqualTo($"Guid:{Id} | Int32:{unchecked((int)BoardVersion)}");
    }

    [Test]
    public async Task AGeneratedVersionBindsNoVersionWhenItWasAlreadyWritten()
    {
        var binder = new RecordingBinder();

        BoardContract.BindUpdate(
            Board(),
            default(ColumnSet).With(1),
            VersionWrite.AlreadyWritten,
            binder.Sink()
        );

        await Assert.That(binder.ToString()).IsEqualTo($"String:Roadmap | Guid:{Id}");
    }

    [Test]
    public async Task AnUpdateAfterTheVersionWasAlreadyWrittenNeedsAChangedColumn()
    {
        var binder = new RecordingBinder();

        await Assert
            .That(() =>
                OrderContract.BindUpdate(
                    Loaded(),
                    default,
                    VersionWrite.AlreadyWritten,
                    binder.Sink()
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(VersionWrite.Checked)]
    [Arguments(VersionWrite.AlreadyWritten)]
    public async Task AnUnversionedEntityRejectsAnEmptySetWhateverTheMode(VersionWrite version)
    {
        var binder = new RecordingBinder();
        var label = new Torpor.Samples.Tests.Labels.Label(Id);

        await Assert
            .That(() => LabelContract.BindUpdate(label, default, version, binder.Sink()))
            .Throws<ArgumentException>();
    }

    private static Order Loaded()
    {
        using var reader = OrderRows.Single(Id, "draft", notes: null, placedAt: null);

        return OrderContract.Load(reader);
    }

    private static Torpor.Testing.Publishing.RowVersions.Board Board()
    {
        var board = new Torpor.Testing.Publishing.RowVersions.Board(Id, "Roadmap");

        BoardContract.AcceptGeneratedVersion(board, BoardVersion);

        return board;
    }
}
