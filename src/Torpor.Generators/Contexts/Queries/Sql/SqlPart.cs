namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// One piece of the text of a <c>[Sql]</c> query, found by the scanner (ADR-0023, Decision 6).
/// <see cref="Start"/> and <see cref="Length"/> are positions in the text the attribute holds,
/// which the source map turns into a place in the source file.
/// </summary>
internal abstract record SqlPart(int Start, int Length);

/// <summary>Text that is SQL as it is: copied to the query unchanged. A <c>{{</c> or <c>}}</c> is the text of one brace.</summary>
internal sealed record SqlText(string Value, int Start, int Length) : SqlPart(Start, Length);

/// <summary>A <c>{...}</c>: what is between the braces, not read yet.</summary>
internal sealed record SqlPlaceholder(string Body, int Start, int Length) : SqlPart(Start, Length);

/// <summary>A <c>:name</c>: the parameter of the method it names, by its exact name.</summary>
internal sealed record SqlParameterName(string Name, int Start, int Length)
    : SqlPart(Start, Length);

/// <summary>A <c>}</c> that closes no placeholder and is not written <c>}}</c>.</summary>
internal sealed record SqlStrayBrace(int Start, int Length) : SqlPart(Start, Length);

/// <summary>A <c>{</c> that has no closing <c>}</c> before another <c>{</c>, a line break or the end of the text.</summary>
internal sealed record SqlUnclosedPlaceholder(string Text, int Start, int Length)
    : SqlPart(Start, Length);

/// <summary>A string, quoted identifier, block comment or dollar-quoted string that is never closed: it runs to the end of the text, and so would any placeholder after it.</summary>
internal sealed record SqlUnclosedRegion(string What, int Start, int Length)
    : SqlPart(Start, Length);
