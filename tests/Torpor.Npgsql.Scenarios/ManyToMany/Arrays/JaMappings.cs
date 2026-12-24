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
