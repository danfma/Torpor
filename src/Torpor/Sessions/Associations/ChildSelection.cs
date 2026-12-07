using Torpor.Sql;

namespace Torpor.Sessions.Associations;

/// <summary>What the select of one collection edge reads: the child's shape and the column that holds the owner's key.</summary>
/// <param name="Shape">The shape of the child entity.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key.</param>
internal readonly record struct ChildSelection(EntityShape Shape, string ForeignKeyColumn);
