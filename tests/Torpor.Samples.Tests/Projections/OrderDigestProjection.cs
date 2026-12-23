using System.Data.Common;
using Ordering.Domain.Orders;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Projections;

/// <summary>
/// The projection of <see cref="OrderDigest"/> written by hand against the public port, as the
/// generator writes one for <c>Transformers.AliasToBean&lt;T&gt;()</c> (ADR-0006, Decision 7).
/// </summary>
internal readonly struct OrderDigestProjection : IProjection<OrderDigest>
{
    private const int Id = 0;
    private const int Number = 1;
    private const int Notes = 2;
    private const int Lines = 3;

    private static readonly ProjectionShape Members = ProjectionShape.Create(
        "Torpor.Samples.Tests.Projections.OrderDigest",
        ProjectionMember.Needed("Id", "Id", "id"),
        ProjectionMember.Needed("Number", "Number", "number"),
        ProjectionMember.Needed("Notes", "Notes", "notes"),
        ProjectionMember.Optional("Lines", "Lines", "lines")
    );

    public static ProjectionShape Shape => Members;

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) =>
        conversions.EnsureReadable<OrderId>("Id");

    public static OrderDigest Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    )
    {
        var digest = new OrderDigest(
            reader.IsDBNull(columns[Id])
                ? throw Members.NullInMember(Id, reader.GetName(columns[Id]))
                : conversions.Read<OrderId>(reader, columns[Id]),
            reader.IsDBNull(columns[Number])
                ? throw Members.NullInMember(Number, reader.GetName(columns[Number]))
                : reader.GetString(columns[Number]),
            reader.IsDBNull(columns[Notes]) ? null : reader.GetString(columns[Notes])
        );

        if (columns.Has(Lines))
        {
            digest.Lines = reader.GetInt32(columns[Lines]);
        }

        return digest;
    }
}
