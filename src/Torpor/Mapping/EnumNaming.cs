using Torpor.Layout;

namespace Torpor.Mapping;

/// <summary>
/// How the members of an enum are named in the database when the enum is stored as text or as a
/// native PostgreSQL enum (ADR-0021, Decision 1b). The generator computes every name at compile time.
/// </summary>
/// <remarks>
/// Names are made of the words of the member name: an underscore ends a word, a word ends before an
/// upper-case letter that follows a lower-case letter or a digit, and inside a run of upper-case
/// letters before the last one when a lower-case letter follows (<c>HTTPError</c> has the words
/// <c>HTTP</c> and <c>Error</c>). A digit stays with the word before it.
/// </remarks>
public enum EnumNaming
{
    /// <summary>The words with their first letter upper-case, joined: <c>HTTPError</c> is <c>HttpError</c>. The default.</summary>
    PascalCase = EnumNamingValues.PascalCase,

    /// <summary>The words lower-case, joined with an underscore: <c>OrderPlaced</c> is <c>order_placed</c>.</summary>
    SnakeCase = EnumNamingValues.SnakeCase,

    /// <summary>The words lower-case, joined with a hyphen: <c>OrderPlaced</c> is <c>order-placed</c>.</summary>
    KebabCase = EnumNamingValues.KebabCase,

    /// <summary>The words upper-case, joined with an underscore: <c>OrderPlaced</c> is <c>ORDER_PLACED</c>.</summary>
    UpperSnakeCase = EnumNamingValues.UpperSnakeCase,

    /// <summary>The C# member name exactly as declared, with no transformation.</summary>
    AsDeclared = EnumNamingValues.AsDeclared,
}
