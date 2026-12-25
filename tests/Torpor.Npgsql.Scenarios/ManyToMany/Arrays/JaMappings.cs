using System;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.ManyToMany.Arrays;

public sealed class JaTicketIdConverter : IValueConverter<JaTicketId, Guid>
{
    public static Guid ToProvider(JaTicketId value) => value.Value;

    public static JaTicketId FromProvider(Guid value) => JaTicketId.From(value);
}

internal sealed class JaBoardMapping : ClassMapping<JaBoard>
{
    public JaBoardMapping()
    {
        Table("ja_boards");
        Id<Guid>("_id").Column("id");
        Version<uint>("_version").Column("xmin").Generated(VersionGeneration.Always);

        ManyToMany<JaDay>("_days").Table("ja_board_days").Key("board_id").ManyToMany("day_id");

        ManyToMany<JaPrice>("_prices")
            .Table("ja_board_prices")
            .Key("board_id")
            .ManyToMany("price_id");

        ManyToMany<JaSeat>("_seats")
            .Table("ja_board_seats")
            .Key("board_id")
            .ManyToMany("aisle", "number");

        ManyToMany<JaSlot>("_slots").Table("ja_board_slots").Key("board_id").ManyToMany("slot_id");

        ManyToMany<JaNumber>("_numbers")
            .Table("ja_board_numbers")
            .Key("board_id")
            .ManyToMany("number_id");

        ManyToMany<JaTicket>("_tickets")
            .Table("ja_board_tickets")
            .Key("board_id")
            .ManyToMany("ticket_id");

        ManyToMany<JaWord>("_words").Table("ja_board_words").Key("board_id").ManyToMany("word_id");
    }
}

internal sealed class JaNumberMapping : ClassMapping<JaNumber>
{
    public JaNumberMapping()
    {
        Table("ja_numbers");
        Id<long>("_id").Column("id");
    }
}

internal sealed class JaTicketMapping : ClassMapping<JaTicket>
{
    public JaTicketMapping()
    {
        Table("ja_tickets");
        Id<JaTicketId>("_id").Column("id").ConvertedBy<JaTicketIdConverter, Guid>();
    }
}

internal sealed class JaWordMapping : ClassMapping<JaWord>
{
    public JaWordMapping()
    {
        Table("ja_words");
        Id<string>("_id").Column("id");
    }
}

internal sealed class JaSlotMapping : ClassMapping<JaSlot>
{
    public JaSlotMapping()
    {
        Table("ja_slots");
        Id<short>("_id").Column("id");
    }
}

internal sealed class JaPriceMapping : ClassMapping<JaPrice>
{
    public JaPriceMapping()
    {
        Table("ja_prices");
        Id<decimal>("_id").Column("id");
    }
}

internal sealed class JaDayMapping : ClassMapping<JaDay>
{
    public JaDayMapping()
    {
        Table("ja_days");
        Id<DateOnly>("_id").Column("id");
    }
}

internal sealed class JaSeatMapping : ClassMapping<JaSeat>
{
    public JaSeatMapping()
    {
        Table("ja_seats");

        ComponentAsId<JaSeatKey>("_id", key =>
        {
            key.Property(k => k.Aisle).Column("aisle");
            key.Property(k => k.Number).Column("number");
        });
    }
}
