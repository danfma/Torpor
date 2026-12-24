using System.Collections.Generic;
using Torpor.Sessions.Queries;
using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>The rejections of SQL text that every registry holds, stateless and shared.</summary>
internal static class SqlTextConversions
{
    private const string DeclareIt = "declare the variable as SqlFragment";

    private const string CombineThem = "combine it with And or Or";

    private static readonly string Fragment = TypeNames.Of<SqlFragment>();

    /// <summary>Gets the rejection of a fragment itself, for the hole typed <see cref="object"/>.</summary>
    public static ValueConversion<SqlFragment> Single { get; } =
        new SqlTextConversion<SqlFragment>(Fragment, DeclareIt);

    /// <summary>Gets every rejection.</summary>
    public static IReadOnlyList<ValueConversion> All { get; } =
    [
        Single,
        new SqlTextConversion<SqlFragment?>(Fragment + "?", DeclareIt),
        new SqlTextConversion<SqlFragment[]>(Fragment + "[]", CombineThem),
        new SqlTextConversion<List<SqlFragment>>($"List<{Fragment}>", CombineThem),
    ];
}
