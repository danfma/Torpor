using System.Collections.Generic;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Fragments;

/// <summary>
/// The types through which a fragment could reach a hole as a value, which every registry rejects
/// (ADR-0042, Decision 4).
/// </summary>
internal static class FragmentRejections
{
    private const string DeclareIt = "declare the variable as SqlFragment";

    private const string CombineThem = "combine it with And or Or";

    public static void AddTo(ValueConversionsBuilder conversions)
    {
        var fragment = TypeNames.Of<SqlFragment>();

        conversions.RejectSqlText<SqlFragment>(fragment, DeclareIt);
        conversions.RejectSqlText<SqlFragment?>(fragment + "?", DeclareIt);
        conversions.RejectSqlText<SqlFragment[]>(fragment + "[]", CombineThem);
        conversions.RejectSqlText<List<SqlFragment>>($"List<{fragment}>", CombineThem);
    }
}
