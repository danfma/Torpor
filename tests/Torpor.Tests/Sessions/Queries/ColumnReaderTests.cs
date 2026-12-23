using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Inheritance;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>ADR-0041, slice 1: a generated column reads its value as hydration does.</summary>
public sealed class ColumnReaderTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly DateTimeOffset SentAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Test]
    public async Task EachColumnReadsWhatHydrationReads()
    {
        var reader = new ColumnReader(Id, "S-1", "High", 1, "olleh", SentAt);
        var shipment = Hydrated<ShipmentPersistence, Shipment, ShipmentSnapshot>(reader);

        var code = ShipmentColumns.Code;
        var urgency = ShipmentColumns.Urgency;
        var rank = ShipmentColumns.Rank;
        var note = ShipmentColumns.Note;
        var sentAt = ShipmentColumns.SentAt;

        await Assert.That(code.Read(reader, code.Ordinal)).IsEqualTo(shipment.Code);
        await Assert.That(urgency.Read(reader, urgency.Ordinal)).IsEqualTo(shipment.Urgency);
        await Assert.That(rank.Read(reader, rank.Ordinal)).IsEqualTo(shipment.Rank);
        await Assert.That(note.Read(reader, note.Ordinal)).IsEqualTo(shipment.Note);
        await Assert.That(sentAt.Read(reader, sentAt.Ordinal)).IsEqualTo(shipment.SentAt!.Value);

        await Assert.That(shipment.Note).IsEqualTo("hello");
    }

    [Test]
    public async Task AColumnOfASubtypeReadsWhatHydrationReads()
    {
        var vessel = SeaFreightColumns.Vessel;
        var berth = SeaFreightColumns.Berth;

        var values = new object[vessel.Shape.ColumnCount];
        values[vessel.Ordinal] = "Aurora";
        values[berth.Ordinal] = 9;

        var reader = new ColumnReader(values);

        await Assert.That(vessel.Read(reader, vessel.Ordinal)).IsEqualTo("Aurora");
        await Assert.That(berth.Read(reader, berth.Ordinal)).IsEqualTo(9);
    }

    [Test]
    public async Task AColumnIsNamedAfterItsGeneratedMember()
    {
        await Assert.That(ShipmentColumns.SentAt.MemberName).IsEqualTo("SentAt");
        await Assert.That(ShipmentColumns.Code.MemberName).IsEqualTo("Code");
        await Assert.That(SeaFreightColumns.Vessel.MemberName).IsEqualTo("Vessel");
    }

    private static TEntity Hydrated<TPersistence, TEntity, TSnapshot>(ColumnReader reader)
        where TPersistence : IEntityPersistence<TEntity, Guid, TSnapshot>
        where TEntity : class
        where TSnapshot : struct => TPersistence.Hydrate(reader, default(OrderedColumns), Id);
}

internal readonly record struct ShipmentCode(string Value);

internal enum Urgency
{
    Low,
    High,
}

internal sealed class ShipmentCodeConverter : IValueConverter<ShipmentCode, string>
{
    static ShipmentCode IValueConverter<ShipmentCode, string>.FromProvider(string value) =>
        new(value);

    static string IValueConverter<ShipmentCode, string>.ToProvider(ShipmentCode value) =>
        value.Value;
}

internal sealed class MirroredTextConverter : IValueConverter<string, string>
{
    static string IValueConverter<string, string>.FromProvider(string value) =>
        new(value.Reverse().ToArray());

    static string IValueConverter<string, string>.ToProvider(string value) =>
        new(value.Reverse().ToArray());
}

internal sealed class Shipment
{
    private readonly Guid _id;
    private readonly ShipmentCode _code;
    private readonly Urgency _urgency;
    private readonly Urgency _rank;
    private readonly string _note = "";
    private readonly DateTimeOffset? _sentAt;

    public Guid Id => _id;

    public ShipmentCode Code => _code;

    public Urgency Urgency => _urgency;

    public Urgency Rank => _rank;

    public string Note => _note;

    public DateTimeOffset? SentAt => _sentAt;
}

internal sealed class ShipmentMapping : ClassMapping<Shipment>
{
    public ShipmentMapping()
    {
        Table("shipments");
        Id<Guid>("_id").Column("id");
        Field<ShipmentCode>("_code").Column("code").ConvertedBy<ShipmentCodeConverter, string>();
        Field<Urgency>("_urgency").Column("urgency").AsString();
        Field<Urgency>("_rank").Column("rank");
        Field<string>("_note").Column("note").ConvertedBy<MirroredTextConverter, string>();
        Field<DateTimeOffset?>("_sentAt").Column("sent_at");
    }
}
