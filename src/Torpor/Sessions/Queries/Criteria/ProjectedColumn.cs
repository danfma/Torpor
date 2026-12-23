using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>What a projection keeps of its column, without the column's type argument.</summary>
/// <param name="Ordinal">The column's ordinal in the entity's shape.</param>
/// <param name="MemberName">The generated member that holds the column, the default alias.</param>
/// <param name="ValueType">The column's value type, never its nullable form.</param>
/// <param name="Read">The column's reader, a <c>Func&lt;DbDataReader, int, TValue&gt;</c> of <paramref name="ValueType"/>.</param>
internal sealed record ProjectedColumn(
    int Ordinal,
    string MemberName,
    Type ValueType,
    Delegate Read
);
