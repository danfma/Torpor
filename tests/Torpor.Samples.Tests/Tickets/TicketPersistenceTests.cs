using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using Torpor.Sql;
using TicketContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Tickets.TicketPersistence,
    Torpor.Samples.Tests.Tickets.Ticket,
    System.Guid,
    Torpor.Samples.Tests.Tickets.TicketSnapshot
>;

namespace Torpor.Samples.Tests.Tickets;

public sealed class TicketPersistenceTests
{
    private static readonly Guid Id = Guid.Parse("3b1f7a52-6a0e-4c43-9e5f-2f0d0c1a7e11");

    [Test]
    public async Task TheKeyIsAtItsOwnShapeOrdinal()
    {
        await Assert
            .That(string.Join(",", TicketContract.Shape.KeyOrdinals.ToArray()))
            .IsEqualTo("1");
    }

    [Test]
    public async Task ReadIdReadsTheKeyAtItsOrdinalAndHydrateReadsOnlyTheOtherColumn()
    {
        using var reader = new RowReader([("summary", "Broken link"), ("id", Id)]);

        reader.Read();

        var columns = default(OrderedColumns);
        var id = TicketContract.ReadId(reader, columns);
        var ticket = TicketContract.Hydrate(reader, columns, id);

        await Assert.That(ticket.Id).IsEqualTo(Id);
        await Assert.That(ticket.Summary).IsEqualTo("Broken link");
        await Assert.That(reader.TypedReads).IsEqualTo("GetGuid(1),GetString(0)");
    }

    [Test]
    public async Task ReadsTheKeyThroughTheColumnMapToo()
    {
        using var reader = new RowReader([("id", Id), ("summary", "Broken link")]);

        reader.Read();

        var columns = new ReversedColumns(2);
        var ticket = TicketContract.Hydrate(
            reader,
            columns,
            TicketContract.ReadId(reader, columns)
        );

        await Assert.That(ticket.Id).IsEqualTo(Id);
        await Assert.That(ticket.Summary).IsEqualTo("Broken link");
        await Assert.That(reader.TypedReads).IsEqualTo("GetGuid(0),GetString(1)");
    }
}
