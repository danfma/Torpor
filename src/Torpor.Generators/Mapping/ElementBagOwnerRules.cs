using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Mapping;

/// <summary>
/// What an element collection (ADR-0036) needs of its owner: a key column per column of the owner's
/// key, the tenant column of a tenant-scoped owner, and a version for an explicit optimistic lock.
/// A flat mapping and a hierarchy root are checked as they are read; a subclass mapping, whose key,
/// tenant and version are its root's, once the hierarchy is resolved.
/// </summary>
internal static class ElementBagOwnerRules
{
    /// <summary>
    /// The rules of a bag a subclass mapping declares, against the owner its root gives it.
    /// </summary>
    /// <returns><see langword="false"/> when the bag cannot be generated.</returns>
    public static bool ValidateInherited(
        ElementBagOwner owner,
        ElementBagMap bag,
        Action<Microsoft.CodeAnalysis.DiagnosticDescriptor, string[]> report
    )
    {
        var valid = ValidateKeyColumnCount(owner, bag.FieldName, bag.KeyColumns.Count, report);
        valid &= ValidateDeclaredTenant(owner, bag.FieldName, bag.TenantDeclared, report);
        ReportIneffectiveLock(owner, bag.FieldName, bag.LockDeclared, report);

        // A declared tenant column was compared with the others as the mapping was read.
        if (bag.TenantDeclared || owner.TenantColumn is not { } tenant)
        {
            return valid;
        }

        var taken = bag
            .KeyColumns.Concat(bag.ElementColumns.Select(column => column.ColumnName))
            .FirstOrDefault(column =>
                string.Equals(column, tenant, StringComparison.OrdinalIgnoreCase)
            );

        if (taken is null)
        {
            return valid;
        }

        if (taken == tenant)
        {
            report(
                MappingDiagnostics.InvalidElementBagTenantColumn,
                [bag.FieldName, $"tenant column '{tenant}' collides with column '{taken}'"]
            );
        }
        else
        {
            report(MappingDiagnostics.ColumnsDifferOnlyInCase, [$"'{taken}', '{tenant}'"]);
        }

        return false;
    }

    /// <summary>TORP0112 when the key columns do not match the owner's key; nothing when the key is unknown.</summary>
    public static bool ValidateKeyColumnCount(
        ElementBagOwner owner,
        string field,
        int keyColumns,
        Action<Microsoft.CodeAnalysis.DiagnosticDescriptor, string[]> report
    )
    {
        if (owner.KeyColumns <= 0 || keyColumns == owner.KeyColumns)
        {
            return true;
        }

        report(
            MappingDiagnostics.KeyColumnCountMismatch,
            [
                field,
                keyColumns.ToString(CultureInfo.InvariantCulture),
                owner.Display,
                owner.KeyColumns.ToString(CultureInfo.InvariantCulture),
            ]
        );

        return false;
    }

    /// <summary>A tenant column declared for an owner that has no tenant.</summary>
    public static bool ValidateDeclaredTenant(
        ElementBagOwner owner,
        string field,
        bool declared,
        Action<Microsoft.CodeAnalysis.DiagnosticDescriptor, string[]> report
    )
    {
        if (!declared || owner.TenantColumn is not null)
        {
            return true;
        }

        report(
            MappingDiagnostics.InvalidElementBagTenantColumn,
            [field, $"owner '{owner.Name}' has no TenantId(...) mapping"]
        );

        return false;
    }

    /// <summary>An explicit optimistic lock that no version of the owner can take.</summary>
    public static void ReportIneffectiveLock(
        ElementBagOwner owner,
        string field,
        bool declaredOn,
        Action<Microsoft.CodeAnalysis.DiagnosticDescriptor, string[]> report
    )
    {
        if (declaredOn && (!owner.IsMutable || !owner.IsVersioned))
        {
            report(
                MappingDiagnostics.IneffectiveElementOptimisticLock,
                [owner.Name, !owner.IsMutable ? "immutable" : "unversioned", field]
            );
        }
    }
}

/// <summary>The owner of an element collection, as the rules of its collections see it.</summary>
/// <param name="Name">The simple name of the class.</param>
/// <param name="Display">The class as messages name it.</param>
/// <param name="KeyColumns">The number of key columns; 0 when unknown.</param>
/// <param name="TenantColumn">The tenant column, or <see langword="null"/> without a tenant.</param>
/// <param name="IsVersioned">Whether it has a version.</param>
/// <param name="IsMutable">Whether it is ever updated.</param>
internal sealed record ElementBagOwner(
    string Name,
    string Display,
    int KeyColumns,
    string? TenantColumn,
    bool IsVersioned,
    bool IsMutable
);
