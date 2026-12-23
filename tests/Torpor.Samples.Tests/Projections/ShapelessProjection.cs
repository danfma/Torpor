using System;
using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Projections;

/// <summary>A broken hand-written projection: asking for its shape throws.</summary>
internal readonly struct ShapelessProjection : IProjection<NumberOnly>
{
    public static ProjectionShape Shape => throw new NotSupportedException("No shape.");

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) { }

    public static NumberOnly Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => throw new NotSupportedException("No shape.");
}
