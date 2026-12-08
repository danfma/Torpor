namespace Torpor.Generators.Contexts.Reading;

/// <summary>
/// The only place that names the context API of the <c>Torpor</c> package as the reader recognizes
/// it. Generator and runtime ship in the same package (ADR-0003), so a rename there must be
/// mirrored here.
/// </summary>
internal static class ContextNames
{
    /// <summary>Metadata name of the attribute that triggers the context pipeline.</summary>
    public const string AggregateAttribute = "Torpor.Contexts.AggregateAttribute";

    /// <summary>Named argument of <c>[Aggregate]</c> that renames the repository property.</summary>
    public const string PropertyArgument = "Property";

    /// <summary>Named argument of <c>[Aggregate]</c> that renames the repository class.</summary>
    public const string RepositoryArgument = "Repository";

    public const string SessionContext = "global::Torpor.Contexts.SessionContext";

    public const string Session = "global::Torpor.Sessions.ISession";

    public const string CancellationToken = "global::System.Threading.CancellationToken";

    public const string TaskNamespace = "System.Threading.Tasks";

    public const string ValueTask = "ValueTask";

    public const string CollectionNamespace = "System.Collections.Generic";

    public const string List = "IList";
}
