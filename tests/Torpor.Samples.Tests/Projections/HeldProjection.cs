using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Samples.Tests.Projections;

/// <summary>Reads <see cref="Held{T}"/>'s member through the factory's value conversions.</summary>
/// <typeparam name="T">The member's type.</typeparam>
internal readonly struct HeldProjection<T> : IProjection<Held<T>>
{
    private static readonly ProjectionShape Members = ProjectionShape.Create(
        "Held",
        ProjectionMember.Needed("Value", "Value", "value")
    );

    public static ProjectionShape Shape => Members;

    public static void Validate(ValueConversions conversions, ProjectionColumnReaders readers) =>
        conversions.EnsureReadable<T>("Value");

    public static Held<T> Read(
        DbDataReader reader,
        ProjectionColumnMap columns,
        ProjectionColumnReaders readers,
        ValueConversions conversions
    ) => new() { Value = conversions.Read<T>(reader, columns[0]) };
}
