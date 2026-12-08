using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Contexts.Binding;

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
        "The aggregate has no mapping in this assembly",
        "'{0}' is listed as an aggregate of '{1}' but has no ClassMapping in this assembly; the context must live in the assembly of its mappings",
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
        "'{0}.{1}Repository' declares partial methods, but '{1}' is not an aggregate of '{0}'; the aggregates are: {2}; add [Aggregate(typeof({1}))] or implement the methods by hand",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotARepositoryQuery = new(
        "TORP0077",
        "The method cannot be a repository query",
        "'{0}' cannot be a repository query: {1}; a repository query is a partial instance method with value parameters, at most one CancellationToken, and one of: no attribute (equality filters by parameter name), [Query] or [Sql]",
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
        "'{0}' returns '{1}' rows, but its query reads '{2}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterMatchesNoMember = new(
        "TORP0080",
        "The parameter matches no mapped member",
        "Parameter '{0}' of '{1}' matches no mapped member of '{2}', so it cannot be an equality filter; the members are: {3}; use [Query] or [Sql] for anything else",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor ParameterTypeDoesNotCompare = new(
        "TORP0081",
        "The parameter's type does not compare with the member",
        "Parameter '{0}' is '{1}', but '{2}.{3}' compares with '{4}' or a numeric type C# converts to it implicitly",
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

    public static readonly DiagnosticDescriptor UnusableAggregateName = new(
        "TORP0096",
        "The name given to an aggregate's repository cannot be used",
        "{0} = \"{1}\" on [Aggregate(typeof({2}))] of '{3}' cannot name the {4}: {5}; remove it to get '{6}', or choose another name",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
