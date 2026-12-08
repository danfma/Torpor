using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts;

/// <summary>
/// The session context's diagnostics (design spike). TORP0100 and up, a range no other rule uses,
/// so the spike cannot collide with work on the main line.
/// </summary>
internal static class ContextDiagnostics
{
    private const string Category = "Torpor.Context";

    public static readonly DiagnosticDescriptor UnmappedAggregate = Error(
        "TORP0100",
        "Aggregate is not mapped",
        "'{0}' is listed as an aggregate of '{1}' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings"
    );

    public static readonly DiagnosticDescriptor UnsupportedReturnType = Error(
        "TORP0101",
        "Return type a repository query cannot produce",
        "'{0}' returns '{1}', which a repository query cannot produce; return ValueTask<IList<{2}>>, ValueTask<{2}?>, ValueTask<{2}>, ValueTask<long> (count) or ValueTask<bool> (exists)"
    );

    public static readonly DiagnosticDescriptor ResultEntityMismatch = Error(
        "TORP0102",
        "Query reads another entity than the method returns",
        "'{0}' returns '{1}' rows, but its query reads '{2}'"
    );

    public static readonly DiagnosticDescriptor ParameterMatchesNoMember = Error(
        "TORP0103",
        "Parameter matches no mapped member",
        "Parameter '{0}' of '{1}' matches no mapped member of '{2}', so it cannot be an equality filter; the members are: {3}"
    );

    public static readonly DiagnosticDescriptor ParameterTypeMismatch = Error(
        "TORP0104",
        "Parameter type does not match the member",
        "Parameter '{0}' is '{1}', but '{2}' compares with '{3}'"
    );

    public static readonly DiagnosticDescriptor UnknownPlaceholderEntity = Error(
        "TORP0105",
        "SQL placeholder names no entity",
        "SQL placeholder '{{{0}}}' names no mapped entity or alias; known: {1}"
    );

    public static readonly DiagnosticDescriptor UnknownMember = Error(
        "TORP0106",
        "Unknown mapped member",
        "{0}: '{1}' has no mapped member '{2}'; the members are: {3}"
    );

    public static readonly DiagnosticDescriptor UnknownQueryParameter = Error(
        "TORP0107",
        "Query parameter is not a method parameter",
        "':{0}' is not a parameter of '{1}'"
    );

    public static readonly DiagnosticDescriptor UnusedParameter = Error(
        "TORP0108",
        "Method parameter not used by the query",
        "Parameter '{0}' of '{1}' is not used by its query"
    );

    public static readonly DiagnosticDescriptor QuerySyntax = Error(
        "TORP0109",
        "Query syntax error",
        "Query: {0}"
    );

    public static readonly DiagnosticDescriptor QueryUnknownSource = Error(
        "TORP0110",
        "Query source is not a repository of the context",
        "Query: '{0}' is not a repository of '{1}'; known: {2}"
    );

    public static readonly DiagnosticDescriptor ComponentCompared = Error(
        "TORP0111",
        "A component is compared as a whole",
        "{0}: '{1}' is a component; compare one of its members: {2}"
    );

    public static readonly DiagnosticDescriptor SqlSyntax = Error(
        "TORP0112",
        "SQL placeholder syntax error",
        "SQL: {0}"
    );

    public static readonly DiagnosticDescriptor NotQueryable = Error(
        "TORP0113",
        "Member cannot be queried",
        "{0}: '{1}' is a database-generated version and cannot be compared (ADR-0016)"
    );

    public static readonly DiagnosticDescriptor QueryUnknownIdentifier = Error(
        "TORP0114",
        "Identifier is neither the range variable nor a parameter",
        "Query: '{0}' is neither the range variable '{1}' nor a parameter of '{2}'"
    );

    public static readonly DiagnosticDescriptor QueryUnsupported = Error(
        "TORP0115",
        "Query construct the criteria runtime cannot run",
        "Query: {0} is not supported yet{1}"
    );

    public static readonly DiagnosticDescriptor QueryUnknownFunction = Error(
        "TORP0116",
        "Unknown SQL function",
        "Query: '{0}' is not a known SQL function; known: {1}; declare others with [SqlFunction] on the context, or use [Sql]"
    );

    public static readonly DiagnosticDescriptor QueryFunctionArity = Error(
        "TORP0117",
        "Wrong number of function arguments",
        "Query: '{0}' takes {1} argument(s) ({2}), but {3} were given"
    );

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
