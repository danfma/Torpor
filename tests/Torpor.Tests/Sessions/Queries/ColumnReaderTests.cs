using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Testing.Kernel;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Inheritance;
using StatelessWorld = Torpor.Tests.Sessions.Stateless.StatelessWorld;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>ADR-0041, slice 1: a generated column reads its value as hydration does.</summary>
public sealed class ColumnReaderTests
{
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly DateTimeOffset SentAt = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

    [Test]
    public async Task EachColumnReadsWhatHydrationReads()
    {
        var code = ConsignmentColumns.Code;
        var urgency = ConsignmentColumns.Urgency;
        var rank = ConsignmentColumns.Rank;
        var note = ConsignmentColumns.Note;
        var sentAt = ConsignmentColumns.SentAt;
        var amount = ConsignmentColumns.WeightAmount;
        var unit = ConsignmentColumns.WeightUnit;
        var carrier = ConsignmentColumns.CarrierId;

        var values = new object[code.Shape.ColumnCount];
        values[0] = Id;
        values[code.Ordinal] = "S-1";
        values[urgency.Ordinal] = "High";
        values[rank.Ordinal] = 1;
        values[note.Ordinal] = "olleh";
        values[sentAt.Ordinal] = SentAt;
        values[amount.Ordinal] = 12.5m;
        values[unit.Ordinal] = "kg";
        values[carrier.Ordinal] = 7;

        var reader = new ColumnReader(values);

        var consignment = Hydrated<ConsignmentPersistence, Consignment, ConsignmentSnapshot>(
            reader
        );

        await Assert.That(code.Read(reader, code.Ordinal)).IsEqualTo(consignment.Code);
        await Assert.That(urgency.Read(reader, urgency.Ordinal)).IsEqualTo(consignment.Urgency);
        await Assert.That(rank.Read(reader, rank.Ordinal)).IsEqualTo(consignment.Rank);
        await Assert.That(note.Read(reader, note.Ordinal)).IsEqualTo(consignment.Note);
        await Assert.That(sentAt.Read(reader, sentAt.Ordinal)).IsEqualTo(consignment.SentAt!.Value);
        await Assert.That(amount.Read(reader, amount.Ordinal)).IsEqualTo(consignment.Weight.Amount);
        await Assert.That(unit.Read(reader, unit.Ordinal)).IsEqualTo(consignment.Weight.Unit);

        await Assert
            .That(consignment.CourierValue)
            .IsEqualTo(new Unloaded<int>(carrier.Read(reader, carrier.Ordinal)));

        await Assert.That(consignment.Note).IsEqualTo("hello");
        await Assert.That(consignment.Code).IsEqualTo(new ConsignmentCode("S-1"));
        await Assert.That(consignment.Urgency).IsEqualTo(Urgency.High);
    }

    [Test]
    public async Task AColumnOfASubtypeReadsWhatHydrationReads()
    {
        var id = Guid.NewGuid();
        var world = new StatelessWorld();

        world.ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(Guid));
            table.Columns.Add("revision", typeof(int));
            table.Columns.Add("weight", typeof(decimal));
            table.Columns.Add("kind", typeof(string));
            table.Columns.Add("flight", typeof(string));
            table.Columns.Add("legs", typeof(int));
            table.Columns.Add("carrier", typeof(string));
            table.Columns.Add("vessel", typeof(string));
            table.Columns.Add("berth", typeof(int));
            table.Rows.Add(id, 1, 20m, "sea", DBNull.Value, DBNull.Value, "MSC", "Aurora", 9);
        });

        using var session = world.Open();

        var sea = (SeaFreight)session.Get<CarriedFreight, Guid>(id)!;

        var vessel = SeaFreightColumns.Vessel;
        var berth = SeaFreightColumns.Berth;
        var values = new object[vessel.Shape.ColumnCount];
        values[vessel.Ordinal] = "Aurora";
        values[berth.Ordinal] = 9;

        var reader = new ColumnReader(values);

        await Assert.That(vessel.Read(reader, vessel.Ordinal)).IsEqualTo(sea.Vessel);
        await Assert.That(berth.Read(reader, berth.Ordinal)).IsEqualTo(sea.Berth!.Value);
    }

    [Test]
    public async Task AColumnIsNamedAfterItsGeneratedMember()
    {
        await Assert.That(ConsignmentColumns.SentAt.MemberName).IsEqualTo("SentAt");
        await Assert.That(ConsignmentColumns.Code.MemberName).IsEqualTo("Code");
        await Assert.That(ConsignmentColumns.WeightAmount.MemberName).IsEqualTo("WeightAmount");
        await Assert.That(ConsignmentColumns.CarrierId.MemberName).IsEqualTo("CarrierId");
        await Assert.That(SeaFreightColumns.Vessel.MemberName).IsEqualTo("Vessel");
    }

    private static TEntity Hydrated<TPersistence, TEntity, TSnapshot>(ColumnReader reader)
        where TPersistence : IEntityPersistence<TEntity, Guid, TSnapshot>
        where TEntity : class
        where TSnapshot : struct => TPersistence.Hydrate(reader, default(OrderedColumns), Id);
}

internal readonly record struct ConsignmentCode(string Value);

internal enum Urgency
{
    Low,
    High,
}

internal sealed class ConsignmentCodeConverter : IValueConverter<ConsignmentCode, string>
{
    static ConsignmentCode IValueConverter<ConsignmentCode, string>.FromProvider(string value) =>
        new(value);

    static string IValueConverter<ConsignmentCode, string>.ToProvider(ConsignmentCode value) =>
        value.Value;
}

internal sealed class MirroredTextConverter : IValueConverter<string, string>
{
    static string IValueConverter<string, string>.FromProvider(string value) =>
        new(value.Reverse().ToArray());

    static string IValueConverter<string, string>.ToProvider(string value) =>
        new(value.Reverse().ToArray());
}

internal readonly record struct ParcelWeight(decimal Amount, string Unit);

internal sealed class Courier : IIdentified<int>
{
    private readonly int _id;

    public int Id => _id;
}

internal sealed class CourierMapping : ClassMapping<Courier>
{
    public CourierMapping()
    {
        Table("carriers");
        Id<int>("_id").Column("id");
    }
}

internal sealed class Consignment
{
    private readonly Guid _id;
    private readonly ConsignmentCode _code;
    private readonly Urgency _urgency;
    private readonly Urgency _rank;
    private readonly string _note = "";
    private readonly DateTimeOffset? _sentAt;
    private readonly ParcelWeight _weight;
    private readonly Reference<Courier, int> _carrier;

    public ParcelWeight Weight => _weight;

    public object? CourierValue => _carrier.Value;

    public Guid Id => _id;

    public ConsignmentCode Code => _code;

    public Urgency Urgency => _urgency;

    public Urgency Rank => _rank;

    public string Note => _note;

    public DateTimeOffset? SentAt => _sentAt;
}

internal sealed class ConsignmentMapping : ClassMapping<Consignment>
{
    public ConsignmentMapping()
    {
        Table("consignments");
        Id<Guid>("_id").Column("id");

        Field<ConsignmentCode>("_code")
            .Column("code")
            .ConvertedBy<ConsignmentCodeConverter, string>();

        Field<Urgency>("_urgency").Column("urgency").AsString();
        Field<Urgency>("_rank").Column("rank");
        Field<string>("_note").Column("note").ConvertedBy<MirroredTextConverter, string>();
        Field<DateTimeOffset?>("_sentAt").Column("sent_at");

        Component<ParcelWeight>("_weight", weight =>
        {
            weight.Property(value => value.Amount);
            weight.Property(value => value.Unit);
        });

        ManyToOne<Courier, int>("_carrier");
    }
}
