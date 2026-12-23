using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Projections;

/// <summary>A hand-written projection whose every row reads as null.</summary>
internal readonly struct NullReadingProjection : IProjection<NumberOnly>
{
    private static readonly ProjectionShape NumberShape = ProjectionShape.Create(
        "NumberOnly",
        ProjectionMember.Needed("Number", "number")
    );

    public static ProjectionShape Shape => NumberShape;

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) { }

    public static NumberOnly Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => null!;
}
