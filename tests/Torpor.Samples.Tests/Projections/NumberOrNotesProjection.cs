using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Projections;

/// <summary>A DTO of an order's number; the other column of the result is optional and ignored.</summary>
public sealed record NumberOnly(string Number);

/// <summary>A DTO of an order's notes; the other column of the result is optional and ignored.</summary>
public sealed record NotesOnly(string Notes);

/// <summary>
/// One type that projects two result types, which the port allows: each implementation has its
/// own shape, numbering the same two columns in opposite orders.
/// </summary>
internal readonly struct NumberOrNotesProjection : IProjection<NumberOnly>, IProjection<NotesOnly>
{
    private static readonly ProjectionShape NumberFirst = ProjectionShape.Create(
        "NumberOnly",
        ProjectionMember.Needed("Number", "number"),
        ProjectionMember.Optional("Notes", "notes")
    );

    private static readonly ProjectionShape NotesFirst = ProjectionShape.Create(
        "NotesOnly",
        ProjectionMember.Needed("Notes", "notes"),
        ProjectionMember.Optional("Number", "number")
    );

    static ProjectionShape IProjection<NumberOnly>.Shape => NumberFirst;

    static ProjectionShape IProjection<NotesOnly>.Shape => NotesFirst;

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) { }

    static NumberOnly IProjection<NumberOnly>.Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => new(reader.GetString(columns[0]));

    static NotesOnly IProjection<NotesOnly>.Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => new(reader.GetString(columns[0]));
}
