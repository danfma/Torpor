using System.Collections.Generic;

namespace Torpor.Generators.Contexts;

/// <summary>
/// The only place that names the context API of the <c>Torpor</c> package and the framework types
/// around it, as the reader recognizes them and the emitter writes them. Generator and runtime
/// ship in the same package (ADR-0003), so a rename there must be mirrored here.
/// </summary>
internal static class ContextNames
{
    /// <summary>Metadata name of the attribute that triggers the context pipeline.</summary>
    public const string AggregateAttribute = "Torpor.Contexts.AggregateAttribute";

    /// <summary>Named argument of <c>[Aggregate]</c> that renames the repository property.</summary>
    public const string PropertyArgument = "Property";

    /// <summary>Named argument of <c>[Aggregate]</c> that renames the repository class.</summary>
    public const string RepositoryArgument = "Repository";

    /// <summary>The base class of a context, as generated code names it.</summary>
    public const string SessionContext = "global::Torpor.Contexts.SessionContext";

    /// <summary>The session a context forwards to, as generated code names it.</summary>
    public const string Session = "global::Torpor.Sessions.ISession";

    /// <summary>The CLR name of <see cref="Session"/>, as a type identity: what a parameter is whatever its annotation.</summary>
    public const string SessionIdentity = "Torpor.Sessions.ISession";

    /// <summary>The property of a context and of a repository that gives the session.</summary>
    public const string SessionProperty = "Session";

    /// <summary>The descriptor of an association to fetch, open: its type argument is the entity.</summary>
    public const string Association = "global::Torpor.Sessions.Associations.Association";

    /// <summary>The CLR name of <see cref="Association"/>, as a type identity starts.</summary>
    public const string AssociationIdentity = "Torpor.Sessions.Associations.Association`1";

    /// <summary>The criteria query of an entity, open: its type argument is the entity.</summary>
    public const string Criteria = "global::Torpor.Sessions.Queries.Criteria.ICriteria";

    /// <summary>The token a query passes on, as generated code names it.</summary>
    public const string CancellationToken = "global::System.Threading.CancellationToken";

    /// <summary>The CLR name of <see cref="CancellationToken"/>, as a type identity.</summary>
    public const string CancellationTokenIdentity = "System.Threading.CancellationToken";

    /// <summary>The result of an asynchronous member, open or not, as generated code names it.</summary>
    public const string ValueTask = "global::System.Threading.Tasks.ValueTask";

    /// <summary>The namespace of the type every query returns.</summary>
    public const string ValueTaskNamespace = "System.Threading.Tasks";

    /// <summary>The simple name of the type every query returns.</summary>
    public const string ValueTaskTypeName = "ValueTask";

    /// <summary>The namespace of the list a query of every row returns.</summary>
    public const string ListNamespace = "System.Collections.Generic";

    /// <summary>The simple name of the list a query of every row returns.</summary>
    public const string ListTypeName = "IList";

    /// <summary>
    /// The namespaces whose attributes say nothing of who implements a partial method, their
    /// nested namespaces included: debugging and code analysis, and JetBrains' annotations.
    /// </summary>
    public static readonly IReadOnlyCollection<string> InertNamespaces =
    [
        "System.Diagnostics",
        "JetBrains.Annotations",
    ];

    /// <summary>
    /// The attributes outside <see cref="InertNamespaces"/> that say nothing of who implements a
    /// partial method, by metadata name.
    /// </summary>
    public static readonly IReadOnlyCollection<string> InertAttributes =
    [
        "System.ObsoleteAttribute",
        "System.ComponentModel.EditorBrowsableAttribute",
        "System.Runtime.CompilerServices.MethodImplAttribute",
    ];

    /// <summary>
    /// The members every context has before the generator adds any: those a class derived from
    /// <c>SessionContext</c> sees of it and of <see cref="object"/>. A repository cannot take one
    /// of these names. A copy of the runtime's, which a test holds against the runtime itself.
    /// </summary>
    public static readonly IReadOnlyCollection<string> ContextMembers =
    [
        SessionProperty,
        "Flush",
        "FlushAsync",
        "BeginTransaction",
        "BeginTransactionAsync",
        "Equals",
        "GetHashCode",
        "GetType",
        "ToString",
        "MemberwiseClone",
        "ReferenceEquals",
        "Finalize",
    ];
}
