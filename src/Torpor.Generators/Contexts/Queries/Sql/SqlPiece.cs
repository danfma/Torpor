namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>One piece of the interpolated string a <c>[Sql]</c> query becomes: SQL text, a bound parameter, or a mapped name the dialect writes.</summary>
internal abstract record SqlPiece;

/// <summary>SQL as written.</summary>
internal sealed record SqlTextPiece(string Text) : SqlPiece;

/// <summary>A parameter of the method, bound as a hole.</summary>
internal sealed record SqlParameterPiece(string Parameter) : SqlPiece;

/// <summary>A mapped table or column: the expression that builds the <c>MappedName</c> hole.</summary>
internal sealed record SqlNamePiece(string Expression) : SqlPiece;
