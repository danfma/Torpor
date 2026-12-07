namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The only place that names runtime types of the <c>Torpor</c> package used by generated code.
/// Generator and runtime ship in the same package (ADR-0003), so a rename there must be mirrored here.
/// </summary>
internal static class TorporRuntime
{
    public const string MappingMismatchException =
        "global::Torpor.Mapping.MappingMismatchException";

    public const string ValueConverter = "global::Torpor.Conversion.IValueConverter";

    /// <summary>The generic runtime contract; generated code closes it with three type arguments.</summary>
    public const string EntityPersistence = "global::Torpor.Sessions.IEntityPersistence";

    public const string MappingCatalog = "global::Torpor.Sessions.MappingCatalog";

    public const string EntityShape = "global::Torpor.Sql.EntityShape";

    public const string EntityAssociations =
        "global::Torpor.Sessions.Associations.EntityAssociations";

    public const string ManyToOneEdge = "global::Torpor.Sessions.Associations.ManyToOneEdge";

    public const string AssociationLoaders = "global::Torpor.Sessions.Loading.AssociationLoaders";

    public const string ColumnSet = "global::Torpor.Sql.ColumnSet";

    public const string ParameterSink = "global::Torpor.Sql.Binding.ParameterSink";
}
