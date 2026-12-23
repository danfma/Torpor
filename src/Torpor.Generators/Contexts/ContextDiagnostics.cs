using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts;

/// <summary>The diagnostics of a session context (ADR-0023, Decision 13).</summary>
internal static class ContextDiagnostics
{
    private const string Category = "Torpor.Context";

    public static readonly DiagnosticDescriptor NotAContextClass = new(
        "TORP0072",
        "The class cannot be a session context",
        "'{0}' has [Aggregate] but cannot be a session context: {1}; declare it as 'public sealed partial class {0}' and let the generator add the base class and the constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnmappedAggregate = new(
        "TORP0073",
        "The aggregate cannot have a repository",
        "'{0}' is listed as an aggregate of '{1}' but {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateAggregateMember = new(
        "TORP0074",
        "Two aggregates produce the same member or are the same entity",
        "Aggregates '{0}' and '{1}' of '{2}' {3}; list each entity once, and set Property = \"…\" or Repository = \"…\" on one [Aggregate] when two entities share a name",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ChildListedAsAggregate = new(
        "TORP0075",
        "The aggregate is a child of a cascading collection",
        "'{0}' is listed as an aggregate of '{1}', but it is a child of the collection {2}.{3} (Cascade.All | Cascade.DeleteOrphans) and its rows are normally reached through '{2}'; remove the [Aggregate], or suppress this warning if '{0}' is also read on its own",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RepositoryWithoutAggregate = new(
        "TORP0076",
        "The repository is of an entity that is not an aggregate",
        "'{0}.{1}' declares partial methods, but {2} or implement them by hand",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotARepositoryQuery = new(
        "TORP0077",
        "The method cannot be a repository query",
        "'{0}' cannot be a repository query: {1}; a repository query is a partial instance method with value parameters, at most one CancellationToken, and one of: no attribute (equality filters by parameter name), [Query] or [Sql]; write anything else by hand over Query()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedQueryResult = new(
        "TORP0078",
        "The return type is not one a repository query produces",
        "'{0}' returns '{1}'{2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ResultOfAnotherEntity = new(
        "TORP0079",
        "The query returns another entity than the one it reads",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SelectedColumnMayBeNull = new(
        "TORP0290",
        "The selected column may be null",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor SelectedTypeDoesNotMatch = new(
        "TORP0291",
        "The type is not the selected column's",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ConstructionDoesNotMatch = new(
        "TORP0292",
        "The 'new' of 'select' does not match the return type",
        "{0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterMatchesNoMember = new(
        "TORP0080",
        "The parameter matches no mapped member, or not exactly one",
        "Parameter '{0}' of '{1}' {2}, so it cannot be an equality filter; the members are: {3}; use [Query] or [Sql] for anything else, or write it by hand over Query()",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterTypeDoesNotCompare = new(
        "TORP0081",
        "The parameter's type does not compare with the member",
        "Parameter '{0}' is '{1}', but {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MemberCannotBeCompared = new(
        "TORP0082",
        "The member cannot be compared",
        "{0}: '{1}' cannot be compared: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MalformedSqlPlaceholder = new(
        "TORP0083",
        "The SQL placeholder is malformed",
        "SQL: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownSqlEntity = new(
        "TORP0084",
        "The SQL placeholder names no mapped entity or alias",
        "SQL placeholder '{0}' {1}; entities: {2}; aliases registered with {{Entity alias}}: {3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownMappedMember = new(
        "TORP0085",
        "The entity has no such mapped member",
        "{0}: '{1}' has no mapped member '{2}'; the members are: {3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownSqlParameter = new(
        "TORP0086",
        "The SQL names a parameter the method does not have",
        "SQL: ':{0}' is not a parameter of '{1}'; the parameters are: {2}; a cast is written '::', and a ':' that is not a parameter is followed by a space",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterNotUsed = new(
        "TORP0087",
        "The parameter is not used by the query",
        "Parameter '{0}' of '{1}' is not used by its query",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterCannotBeBound = new(
        "TORP0088",
        "The parameter is a type SQL cannot bind",
        "Parameter '{0}' is '{1}', a mapped {2}, which SQL cannot bind; pass its identifier or one of its members",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor QuerySyntaxError = new(
        "TORP0089",
        "The query has a syntax error",
        "Query: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownQuerySource = new(
        "TORP0090",
        "The query reads no repository of the context",
        "Query: '{0}' is not a repository of '{1}'; known: {2}; write 'from {3} in {4}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownQueryName = new(
        "TORP0091",
        "The query names neither its range variable nor a parameter",
        "Query: '{0}' is neither the range variable '{1}' nor a parameter of '{2}'{3}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedInQuery = new(
        "TORP0092",
        "The query uses a construct [Query] does not support",
        "Query: {0} is not supported yet{1}; [Query] supports 'from', 'where', 'orderby' and 'select' (the range variable, a member or 'new' of members), comparisons (==, !=, <, <=, >, >=) of a member or a function with a parameter, an enum constant or a literal of its own type, '== null' and '!= null', &&, ||, ! and parentheses, values.Contains(o.Member), ToLower, ToUpper, StartsWith, EndsWith, Contains and ?? on a string member, and the functions lower, upper, trim, length, coalesce, starts_with, like and those [SqlFunction] declares; use [Sql] for anything else",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnknownSqlFunction = new(
        "TORP0093",
        "The query names no known SQL function",
        "Query: '{0}' is not a known SQL function; known: {1}; declare others with [SqlFunction] on the context, or use [Sql]",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor WrongFunctionArguments = new(
        "TORP0094",
        "A function of the query takes other arguments",
        "Query: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnusableSqlFunction = new(
        "TORP0095",
        "A [SqlFunction] declaration cannot be used",
        "[SqlFunction(\"{0}\")] on '{1}' cannot be used: {2}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor QueryDropsNullRows = new(
        "TORP0230",
        "SQL drops the null rows that C# would keep",
        "Query: '{0}' can be null, and SQL drops its null rows from this test, where C# would keep them; {1}",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnusableAggregateName = new(
        "TORP0096",
        "The name given to an aggregate's repository cannot be used",
        "{0} cannot name the {1} of '{2}' in '{3}': {4}; {5}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor MethodSetAside = new(
        "TORP0097",
        "The partial method is not written as a repository query",
        "'{0}' carries [{1}], so Torpor does not write it as a repository query; another generator must implement it, or the attribute must be removed",
        Category,
        DiagnosticSeverity.Info,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RepositoryTooVisible = new(
        "TORP0098",
        "The repository part is more accessible than what it exposes",
        "'{0}.{1}' is declared {2}, but its members expose {3}, which is less accessible; declare the part as internal",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotARepositoryClass = new(
        "TORP0099",
        "The repository part cannot be generated",
        "'{0}.{1}' cannot be a repository: {2}; declare a non-static, non-abstract partial class without a primary constructor and let the generator add its constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnusableForwarderReplacement = new(
        "TORP0100",
        "The member cannot replace a public instance generated member",
        "'{0}.{1}.{2}' is {3} and cannot replace the public instance {5} '{4}'; declare a public instance member or rename it",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
