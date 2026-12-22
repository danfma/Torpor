using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>The rules of many-to-many collections (ADR-0035), <c>TORP0170</c> to <c>TORP0183</c>.</summary>
internal static partial class MappingDiagnostics
{
    public static readonly DiagnosticDescriptor ManyToManyTargetNotMapped = ManyToManyRule(
        "TORP0170",
        "The ManyToMany target is not mapped in this compilation",
        "The target '{1}' of the collection '{0}' has no mapping in this compilation; map it here (a mapping in another assembly cannot be read yet)"
    );

    public static readonly DiagnosticDescriptor InvalidManyToManyTable = ManyToManyRule(
        "TORP0171",
        "Invalid ManyToMany join table",
        "The collection '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor InvalidManyToManyKeys = ManyToManyRule(
        "TORP0172",
        "Invalid ManyToMany key columns",
        "The collection '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor ManyToManyKeyCount = ManyToManyRule(
        "TORP0173",
        "ManyToMany column count differs from the key's leaves",
        ".{1}(...) of the collection '{0}' names {2} column(s) for a key of '{3}' that has {4} leaf(s); name one column per leaf"
    );

    public static readonly DiagnosticDescriptor DuplicateManyToManyColumn = ManyToManyRule(
        "TORP0174",
        "Duplicate ManyToMany join column",
        "The collection '{0}' cannot use the join column '{1}': {2}"
    );

    public static readonly DiagnosticDescriptor ManyToManySharedColumnType = ManyToManyRule(
        "TORP0175",
        "Shared ManyToMany join column has two types",
        "The shared join column '{1}' of the collection '{0}' holds '{2}' for the owner and '{3}' for the target"
    );

    public static readonly DiagnosticDescriptor ManyToManyTableCollision = ManyToManyRule(
        "TORP0176",
        "ManyToMany join table collides with another table",
        "The join table '{0}' of the collection '{1}' collides with {2}"
    );

    public static readonly DiagnosticDescriptor ManyToManyInverseNotOwning = ManyToManyRule(
        "TORP0177",
        "The ManyToMany Inverse is not an owning ManyToMany of the target",
        "The collection '{0}' names '{1}' as its inverse, but '{2}' has no owning ManyToMany field '{1}' of '{3}'"
    );

    public static readonly DiagnosticDescriptor UnsupportedManyToManyCascade = ManyToManyRule(
        "TORP0178",
        "Unsupported ManyToMany Cascade",
        "The cascade of the collection '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor InvalidManyToManyOptimisticLock = ManyToManyRule(
        "TORP0179",
        "Invalid ManyToMany OptimisticLock",
        "The OptimisticLock of the collection '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor GlobalToTenantManyToMany = ManyToManyRule(
        "TORP0180",
        "Global-to-tenant ManyToMany",
        "Global entity '{0}' cannot declare a ManyToMany to tenant-scoped entity '{1}'"
    );

    public static readonly DiagnosticDescriptor InvalidManyToManyColumn = ManyToManyRule(
        "TORP0181",
        "Invalid ManyToMany schema or tenant column",
        "The collection '{0}' {1}"
    );

    public static readonly DiagnosticDescriptor DuplicateManyToMany = ManyToManyRule(
        "TORP0182",
        "Duplicate ManyToMany mapping",
        "The collections {0} of '{1}' {2}"
    );

    public static readonly DiagnosticDescriptor ManyToManyBatchSize = ManyToManyRule(
        "TORP0183",
        "The ManyToMany BatchSize is not a constant of at least 1",
        "The batch size of the collection '{0}' must be a compile-time constant int of at least 1"
    );

    // A method, not a static field: the fields above initialize before any field of this file
    // could, in an order the compiler does not define across the parts of the class.
    private static DiagnosticDescriptor ManyToManyRule(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true);
}
