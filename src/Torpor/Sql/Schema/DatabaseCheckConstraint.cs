using System.Collections.Generic;

namespace Torpor.Sql.Schema;

/// <summary>A check constraint of a table, as a database's catalog has it (ADR-0029).</summary>
/// <param name="Table">The table, qualified by its schema.</param>
/// <param name="Name">The constraint name, exact.</param>
/// <param name="Columns">The columns the constraint involves.</param>
/// <param name="Definition">The constraint as the database writes it back, for messages.</param>
/// <param name="TextValues">The text literals the definition lists, unquoted.</param>
/// <param name="IntegerValues">The integer literals the definition lists.</param>
public sealed record DatabaseCheckConstraint(
    TableName Table,
    string Name,
    IReadOnlyList<string> Columns,
    string Definition,
    IReadOnlyList<string> TextValues,
    IReadOnlyList<long> IntegerValues
);
