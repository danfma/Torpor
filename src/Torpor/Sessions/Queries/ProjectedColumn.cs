using System;

namespace Torpor.Sessions.Queries;

/// <summary>A column of a list, without the column's type argument.</summary>
/// <param name="Ordinal">The column's ordinal in the entity's shape.</param>
/// <param name="ValueType">The column's value type, never its nullable form.</param>
/// <param name="Read">The column's reader, a <c>Func&lt;DbDataReader, int, TValue&gt;</c> of <paramref name="ValueType"/>.</param>
/// <param name="Alias">The member of the result the column fills.</param>
internal sealed record ProjectedColumn(int Ordinal, Type ValueType, Delegate Read, string Alias);
