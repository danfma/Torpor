using System.Collections.Generic;

namespace Torpor.Sql.Schema;

/// <summary>A native enum type, as a database's catalog has it (ADR-0029).</summary>
/// <param name="Name">The type, qualified by its schema.</param>
/// <param name="Labels">The labels, in the type's order.</param>
public sealed record DatabaseEnumType(DatabaseTypeName Name, IReadOnlyList<string> Labels);
