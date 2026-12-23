using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.QueryTexts;

/// <summary>A row of text, one column of it nullable, so the functions of <c>[Query]</c> have something to read.</summary>
public sealed class Caption
{
    private readonly Guid _id;
    private readonly string _title = "";
    private readonly string? _note;

    public Caption(Guid id, string title, string? note)
    {
        _id = id;
        _title = title;
        _note = note;
    }

    private Caption() { }

    public Guid Id => _id;

    public string Title => _title;

    public string? Note => _note;
}

/// <summary>Maps the captions.</summary>
public sealed class CaptionMapping : ClassMapping<Caption>
{
    public CaptionMapping()
    {
        Table("captions");
        Id<Guid>("_id");
        Field<string>("_title");
        Field<string?>("_note");
    }
}
