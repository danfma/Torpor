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

    public const string ColumnMap = "global::Torpor.Sql.IColumnMap";

    public const string WrongClassException = "global::Torpor.Sessions.WrongClassException";

    public const string MappedName = "global::Torpor.Sql.MappedName";

    public const string DiscriminatorFilter = "global::Torpor.Sessions.DiscriminatorFilter";

    public const string JsonScalarType = "global::Torpor.Sql.Syntax.JsonScalarType";

    public const string CriteriaNamespace = "global::Torpor.Sessions.Queries.Criteria";

    public const string Criterion = CriteriaNamespace + ".Criterion";

    public const string IdentifierCriteria = CriteriaNamespace + ".IdentifierCriteria";

    public const string JsonColumn = CriteriaNamespace + ".JsonColumn";

    public const string JsonObjectColumn = CriteriaNamespace + ".JsonObjectColumn";

    public const string JsonDictionaryColumn = CriteriaNamespace + ".JsonDictionaryColumn";

    public const string JsonStringArrayColumn = CriteriaNamespace + ".JsonStringArrayColumn";

    public const string JsonObjectPath = CriteriaNamespace + ".JsonObjectPath";

    public const string JsonScalarPath = CriteriaNamespace + ".JsonScalarPath";

    public const string JsonTextPath = CriteriaNamespace + ".JsonTextPath";

    public const string JsonStringEnumPath = CriteriaNamespace + ".JsonStringEnumPath";

    public const string JsonStringArrayPath = CriteriaNamespace + ".JsonStringArrayPath";

    public const string JsonDictionaryPath = CriteriaNamespace + ".JsonDictionaryPath";

    public const string TableName = "global::Torpor.Sql.TableName";

    public const string ColumnDefinition = "global::Torpor.Sql.ColumnDefinition";

    public const string TenantAssignment = "global::Torpor.Sessions.TenantAssignment";

    public const string AcceptUnsetTenant = TenantAssignment + ".AcceptUnset";

    public const string AcceptPendingTargets = TenantAssignment + ".AcceptPendingTargets";

    public const string TenantMismatchException = "global::Torpor.Sessions.TenantMismatchException";

    public const string TenantOperations = "global::Torpor.Sessions.TenantOperations";

    public const string EntityAssociations =
        "global::Torpor.Sessions.Associations.EntityAssociations";

    public const string ManyToOneEdge = "global::Torpor.Sessions.Associations.ManyToOneEdge";

    public const string KeyColumns = "global::Torpor.Sql.KeyColumns";

    public const string ReferenceField = "global::Torpor.Sessions.Associations.ReferenceField";

    public const string OwnerReference = "global::Torpor.Sessions.Associations.OwnerReference";

    public const string BatchSize = "global::Torpor.Sessions.Associations.BatchSize";

    public const string CollectionFieldReader =
        "global::Torpor.Sessions.Associations.CollectionFieldReader";

    public const string OneToManyEdge = "global::Torpor.Sessions.Associations.OneToManyEdge";

    public const string ElementCollectionEdge =
        "global::Torpor.Sessions.Associations.ElementCollectionEdge";

    public const string ElementCollectionAssociation =
        "global::Torpor.Sessions.Associations.ElementCollectionAssociation";

    public const string ManyToManyEdge = "global::Torpor.Sessions.Associations.ManyToManyEdge";

    public const string ManyToManyAssociation =
        "global::Torpor.Sessions.Associations.ManyToManyAssociation";

    public const string ManyToManyAttachment =
        "global::Torpor.Sessions.Collections.ManyToManyAttachment";

    public const string Cascade = "global::Torpor.Mapping.Cascade";

    public const string EntityOrigin = "global::Torpor.Sessions.EntityOrigin";

    public const string CollectionAttachment =
        "global::Torpor.Sessions.Collections.CollectionAttachment";

    public const string CollectionCascade = "global::Torpor.Sessions.Collections.CollectionCascade";

    public const string BackReference = "global::Torpor.Sessions.Collections.BackReference";

    public const string AssociationLoaders = "global::Torpor.Sessions.Loading.AssociationLoaders";

    public const string ColumnSet = "global::Torpor.Sql.ColumnSet";

    public const string VersionWrite = "global::Torpor.Sql.VersionWrite";

    public const string ParameterSink = "global::Torpor.Sql.Binding.ParameterSink";

    public const string ColumnArrayBinder = "global::Torpor.Sql.Binding.IColumnArrayBinder";

    public const string ColumnSliceLease = "global::Torpor.Sql.Binding.ColumnSliceLease";

    public const string ColumnSliceRentals = "global::Torpor.Sql.Binding.ColumnSliceRentals";
}
