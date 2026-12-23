using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// Completes the many-to-one members of one mapping with what only the other mappings of the
/// compilation know (ADR-0008, Decision 1): the target's identifier column, whose type, converter and
/// getter the foreign key shares, and the shape of the reference graph. It reports TORP0028
/// (the target is not mapped), TORP0029 (the identifier type is not the target's) and TORP0031 (the
/// reference closes a cycle); a mapping with any of them is rejected, like one with a blocking
/// diagnostic of the reader. A target the reader rejected is mapped, so it is not reported as
/// missing: the build fails on its own diagnostic, and the referencing mapping is rejected quietly.
/// </summary>
internal static class ReferenceResolver
{
    /// <summary>Resolves the references of a mapping; a mapping without references is returned as it is.</summary>
    /// <param name="result">What the reader made of the mapping.</param>
    /// <param name="entities">Every mapped entity of the compilation, as other mappings may reference it.</param>
    /// <param name="referenceType">The reference type the assembly declares, which a full reference is closed over (ADR-0022).</param>
    /// <returns>The mapping with its references completed, or no map and the diagnostics.</returns>
    public static MappingResult Resolve(
        MappingResult result,
        MappedEntities entities,
        ReferenceTypeModel referenceType
    )
    {
        if (result.Map is { } map && (map.HasReferences || map.HasCollections))
        {
            return ResolveEntity(result, map, entities, referenceType);
        }

        if (result.Subclass is { } sub && (sub.HasReferences || sub.HasCollections))
        {
            return ResolveSubclass(result, sub, entities, referenceType);
        }

        return result;
    }

    private static MappingResult ResolveEntity(
        MappingResult result,
        EntityMap map,
        MappedEntities entities,
        ReferenceTypeModel referenceType
    )
    {
        var subject = new Subject(
            map.EntityIdentity,
            map.EntityDisplayName,
            map.Tenant,
            map.Identity.Columns,
            [
                .. map
                    .Members.Where(other => other.LendsItsColumns)
                    .SelectMany(other => other.Columns),
            ]
        );

        var (members, collections, diagnostics) = ResolveMembers(
            subject,
            map.Members,
            map.Collections,
            entities,
            referenceType
        );

        var resolved =
            members is null || collections is null
                ? null
                : map with
                {
                    Members = members.Value,
                    Collections = collections.Value,
                };

        if (resolved is not null && CompositeNameConflicts(resolved, diagnostics))
        {
            resolved = null;
        }

        if (
            resolved is not null
            && SharedBackReferences.ReportSharedBackReferences(resolved.Collections, diagnostics)
        )
        {
            resolved = null;
        }

        var all = EquatableArray.From(result.Diagnostics.Concat(diagnostics));

        return result with
        {
            Map = resolved,
            Diagnostics = all,
        };
    }

    private static MappingResult ResolveSubclass(
        MappingResult result,
        SubclassMap sub,
        MappedEntities entities,
        ReferenceTypeModel referenceType
    )
    {
        var root = sub.Root!;

        var subject = new Subject(
            sub.EntityIdentity,
            sub.EntityDisplayName,
            root.Tenant,
            root.IdColumns,
            [.. root.LentColumns],
            AncestorsWithinHierarchy(sub, root)
        );

        var (members, collections, diagnostics) = ResolveMembers(
            subject,
            sub.Members,
            sub.Collections,
            entities,
            referenceType
        );

        var resolved =
            members is null || collections is null
                ? null
                : sub with
                {
                    Members = members.Value,
                    Collections = collections.Value,
                };

        if (resolved is not null && CompositeNameConflicts(resolved, diagnostics))
        {
            resolved = null;
        }

        if (
            resolved is not null
            && SharedBackReferences.ReportSharedBackReferences(resolved.Collections, diagnostics)
        )
        {
            resolved = null;
        }

        var all = EquatableArray.From(result.Diagnostics.Concat(diagnostics));

        return result with
        {
            Subclass = resolved,
            Diagnostics = all,
        };
    }

    private static (
        EquatableArray<MemberMap>? Members,
        EquatableArray<CollectionMap>? Collections,
        List<PipelineDiagnostic> Diagnostics
    ) ResolveMembers(
        Subject subject,
        EquatableArray<MemberMap> sourceMembers,
        EquatableArray<CollectionMap> sourceCollections,
        MappedEntities entities,
        ReferenceTypeModel referenceType
    )
    {
        var diagnostics = new List<PipelineDiagnostic>();
        var known = new Dictionary<string, ReferenceTarget>();

        foreach (var target in entities.Targets)
        {
            // An entity mapped twice is TORP0023's; the first mapping stands for it here.
            if (!known.ContainsKey(target.Identity))
            {
                known.Add(target.Identity, target);
            }
        }

        var rejected = new HashSet<string>(entities.Rejected);
        var owners = KeyOwners(known);

        var members = sourceMembers
            .Select(member =>
                member.IsReference
                    ? Resolved(member, subject, known, owners, rejected, referenceType, diagnostics)
                    : member
            )
            .ToList();

        var collections = sourceCollections
            .Select(collection =>
                ResolvedCollection(
                    collection,
                    subject,
                    known,
                    owners,
                    rejected,
                    referenceType,
                    diagnostics
                )
            )
            .ToList();

        return members.Contains(null) || collections.Contains(null)
            ? (null, null, diagnostics)
            : (
                EquatableArray.From(members.OfType<MemberMap>()),
                EquatableArray.From(collections.OfType<CollectionMap>()),
                diagnostics
            );
    }

    /// <summary>The identities above a subtype up to the root of its hierarchy.</summary>
    private static List<string> AncestorsWithinHierarchy(SubclassMap sub, HierarchyRoot root) =>
        sub
            .AncestorIdentities.TakeWhile(identity => identity != root.EntityIdentity)
            .Append(root.EntityIdentity)
            .ToList();

    private sealed record Subject(
        string EntityIdentity,
        string EntityDisplayName,
        MemberMap? Tenant,
        EquatableArray<MappedColumn> IdentityColumns,
        IReadOnlyList<MappedColumn> LentColumns,
        IReadOnlyList<string>? HierarchyAncestors = null
    )
    {
        /// <summary>Whether a reference to the entity of this identity can hold the subject.</summary>
        public bool IsOrDerivesFrom(string identity) =>
            identity == EntityIdentity || HierarchyAncestors?.Contains(identity) == true;
    }

    /// <summary>
    /// The generated names of composite references' leaves (ADR-0026), which only the resolution
    /// knows, checked by the reader's rules: a descriptor of the columns class (TORP0040) and an
    /// accessor (TORP0008) must not collide with another. Reported on the reference.
    /// </summary>
    /// <returns><see langword="true"/> when one is reported.</returns>
    private static bool CompositeNameConflicts(
        EntityMap map,
        List<PipelineDiagnostic> diagnostics
    ) =>
        CompositeNameConflicts(
            map.TypeStem,
            map.Identity.Kind == MemberKind.ComponentId,
            map.CriteriaType,
            map.Members,
            map.Collections,
            map.ElementCollections,
            map.ManyToMany,
            map.CriteriaColumns,
            diagnostics
        );

    private static bool CompositeNameConflicts(
        SubclassMap sub,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var root = sub.Root!;
        var chainMembers = EquatableArray.From(root.AncestorMembers.Concat(sub.Members));
        var chainCollections = EquatableArray.From(
            root.AncestorCollections.Concat(sub.Collections)
        );

        return CompositeNameConflicts(
            sub.TypeStem,
            root.HasComponentId,
            sub.CriteriaType,
            chainMembers,
            chainCollections,
            EquatableArray.From(root.AncestorElementCollections.Concat(sub.ElementCollections)),
            default,
            SubclassMap.CriteriaColumnsOf(chainMembers),
            diagnostics
        );
    }

    private static bool CompositeNameConflicts(
        string typeStem,
        bool hasComponentId,
        string criteriaType,
        EquatableArray<MemberMap> members,
        EquatableArray<CollectionMap> collections,
        EquatableArray<ElementBagMap> elementCollections,
        EquatableArray<ManyToManyMap> manyToMany,
        EquatableArray<CriteriaColumn> criteriaColumns,
        List<PipelineDiagnostic> diagnostics
    )
    {
        if (!members.Any(GeneratedNameConflicts.IsComposite))
        {
            return false;
        }

        var reported = false;

        foreach (
            var conflict in GeneratedNameConflicts.Criteria(
                typeStem,
                hasComponentId,
                criteriaType,
                criteriaColumns
            )
        )
        {
            var composite =
                GeneratedNameConflicts.IsComposite(conflict.Member) ? conflict.Member
                : conflict.Other is { } other && GeneratedNameConflicts.IsComposite(other) ? other
                : null;

            if (composite is null)
            {
                continue;
            }

            Report(
                diagnostics,
                MappingDiagnostics.CriteriaMemberConflict,
                composite.Reference!,
                conflict.Name,
                conflict.Source,
                conflict.Against
            );
            reported = true;
        }

        foreach (
            var conflict in GeneratedNameConflicts.Accessors(
                members,
                collections,
                elementCollections,
                manyToMany
            )
        )
        {
            var composite = conflict.Members.FirstOrDefault(member =>
                member.CompositeAccessorNames.Any(name =>
                    conflict.Names.Contains(name, StringComparer.OrdinalIgnoreCase)
                )
            );

            if (composite is null)
            {
                continue;
            }

            Report(
                diagnostics,
                MappingDiagnostics.DuplicateMember,
                composite.Reference!,
                string.Join(", ", conflict.Names.Select(name => $"'{name}'"))
            );
            reported = true;
        }

        return reported;
    }

    /// <summary>The member completed, or <see langword="null"/> when its reference rejects the mapping.</summary>
    private static MemberMap? Resolved(
        MemberMap member,
        Subject map,
        Dictionary<string, ReferenceTarget> known,
        Dictionary<string, List<string>> owners,
        HashSet<string> rejected,
        ReferenceTypeModel referenceType,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var reference = member.Reference!;

        if (!known.TryGetValue(reference.TargetIdentity, out var target))
        {
            if (rejected.Contains(reference.TargetIdentity))
            {
                return null;
            }

            Report(
                diagnostics,
                MappingDiagnostics.ReferenceTargetNotMapped,
                reference,
                member.FieldName,
                reference.TargetDisplay
            );

            return null;
        }

        if (reference.IdIdentity != target.IdIdentity)
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceIdentifierMismatch,
                reference,
                member.FieldName,
                reference.TargetDisplay,
                reference.IdDisplay,
                target.IdDisplay ?? target.IdColumn.FieldTypeDisplay
            );

            return null;
        }

        var columnCount = reference.IsComposite ? reference.KeyColumns.Count : 1;

        if (columnCount != target.IdColumns.Count)
        {
            Report(
                diagnostics,
                MappingDiagnostics.KeyColumnCountMismatch,
                reference,
                member.FieldName,
                columnCount.ToString(CultureInfo.InvariantCulture),
                reference.TargetDisplay,
                target.IdColumns.Count.ToString(CultureInfo.InvariantCulture)
            );

            return null;
        }

        if (map.Tenant is null && target.IsTenantScoped)
        {
            Report(
                diagnostics,
                MappingDiagnostics.GlobalToTenantAssociation,
                reference,
                map.EntityDisplayName,
                target.Display
            );

            return null;
        }

        if (Reaches(target.Identity, map.EntityIdentity, known, owners))
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceCycle,
                reference,
                $"reference '{member.FieldName}'",
                map.EntityDisplayName,
                reference.TargetDisplay
            );

            return null;
        }

        var states = reference.IsKeyOnly
            ? null
            : ClosedOver(member, reference, referenceType, diagnostics);

        if (states is null && !reference.IsKeyOnly)
        {
            return null;
        }

        if (reference.IsComposite)
        {
            return CompositeResolved(member, map, target, states, diagnostics);
        }

        return member with
        {
            Columns = EquatableArray.From([KeyColumn(member, target)]),
            Reference = reference with
            {
                TargetId = target.IdAccessor,
                TargetTenant = target.Tenant,
                TargetPersistence = target.Persistence,
                TargetIsHierarchyType = target.HierarchyRootIdentity is not null,
                States = states,
            },
        };
    }

    /// <summary>
    /// A reference to a composite key (ADR-0026, Decision 3): each leaf of the target's key gives its
    /// type, converter and getter to the column at its position. A column another member of the entity
    /// maps is shared: its type must be the leaf's (TORP0114), and the reference keeps only its own
    /// columns as physical ones. <see langword="null"/> when it is reported.
    /// </summary>
    private static MemberMap? CompositeResolved(
        MemberMap member,
        Subject map,
        ReferenceTarget target,
        ReferenceStates? states,
        List<PipelineDiagnostic> diagnostics
    )
    {
        var reference = member.Reference!;
        var mapped = map.LentColumns;

        var leaves = new List<ReferenceLeaf>();

        for (var position = 0; position < target.IdColumns.Count; position++)
        {
            var leaf = target.IdColumns[position];
            var name = reference.KeyColumns[position];
            var isShared = reference.SharedColumns.Contains(name);

            if (isShared && mapped.FirstOrDefault(column => column.ColumnName == name) is { } other)
            {
                if (other.StoredType != leaf.StoredType)
                {
                    Report(
                        diagnostics,
                        MappingDiagnostics.SharedColumnTypeMismatch,
                        reference,
                        name,
                        member.FieldName,
                        other.StoredType,
                        leaf.StoredType
                    );

                    return null;
                }
            }

            leaves.Add(
                new ReferenceLeaf(
                    leaf.Name,
                    leaf with
                    {
                        ColumnName = name,
                        NullHandling = reference.IsNullable
                            ? NullHandling.ReadAsNull
                            : NullHandling.None,
                    },
                    isShared
                )
            );
        }

        return member with
        {
            Columns = EquatableArray.From(
                leaves.Where(leaf => !leaf.IsShared).Select(leaf => leaf.Column)
            ),
            Reference = reference with
            {
                TargetId = target.IdAccessor,
                TargetTenant = target.Tenant,
                TargetPersistence = target.Persistence,
                TargetIsHierarchyType = target.HierarchyRootIdentity is not null,
                States = states,
                Leaves = EquatableArray.From(leaves),
            },
        };
    }

    /// <summary>
    /// The domain's reference type closed over a full reference (ADR-0022, Decision 2): TORP0068 when
    /// the assembly names none, TORP0070 when it cannot be closed over this target and key. A type
    /// that was refused is reported once, at its declaration (TORP0069), so the mapping is rejected
    /// quietly. <see langword="null"/> when the mapping is rejected.
    /// </summary>
    private static ReferenceStates? ClosedOver(
        MemberMap member,
        ReferenceMap reference,
        ReferenceTypeModel referenceType,
        List<PipelineDiagnostic> diagnostics
    )
    {
        if (!referenceType.IsDeclared)
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceTypeNotDeclared,
                reference,
                member.Name
            );

            return null;
        }

        if (referenceType.Shape is not { } shape)
        {
            return null;
        }

        if (
            shape.TryClose(
                reference.Facts!,
                reference.TargetType,
                reference.IdType,
                reference.TargetDisplay,
                reference.IdDisplay,
                out var problem
            )
            is not { } states
        )
        {
            Report(
                diagnostics,
                MappingDiagnostics.ReferenceTypeConstraint,
                reference,
                referenceType.Display,
                reference.TargetDisplay,
                reference.IdDisplay,
                member.Name,
                problem!
            );

            return null;
        }

        return states;
    }

    /// <summary>
    /// The collection completed with its child's foreign key column and back-reference field type
    /// (ADR-0009, Decision 8), or <see langword="null"/> when the child is not mapped (TORP0033) or
    /// its <c>Inverse</c> is not a <c>ManyToOne</c> back to this entity (TORP0035). A child the reader
    /// rejected is mapped, so it is not reported as missing: the build fails on its own diagnostic.
    /// </summary>
    private static CollectionMap? ResolvedCollection(
        CollectionMap collection,
        Subject map,
        Dictionary<string, ReferenceTarget> known,
        Dictionary<string, List<string>> owners,
        HashSet<string> rejected,
        ReferenceTypeModel referenceType,
        List<PipelineDiagnostic> diagnostics
    )
    {
        if (!known.TryGetValue(collection.ChildIdentity, out var child))
        {
            if (!rejected.Contains(collection.ChildIdentity))
            {
                diagnostics.Add(
                    PipelineDiagnostic.OfSpan(
                        MappingDiagnostics.CollectionChildNotMapped,
                        collection.Call,
                        EquatableArray.From([collection.FieldName, collection.ChildDisplay])
                    )
                );
            }

            return null;
        }

        var inverse = collection.IsKeyOwning
            ? null
            : child.BackReferences.FirstOrDefault(back =>
                back.FieldName == collection.InverseField
                && map.IsOrDerivesFrom(back.TargetIdentity)
            );

        if (map.Tenant is null && child.IsTenantScoped)
        {
            diagnostics.Add(
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.GlobalToTenantAssociation,
                    collection.Call,
                    EquatableArray.From([map.EntityDisplayName, child.Display])
                )
            );

            return null;
        }

        if (collection.IsKeyOwning)
        {
            return KeyOwningCollection(collection, map, child, known, owners, diagnostics);
        }

        if (inverse is null)
        {
            diagnostics.Add(
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.CollectionInverseNotAReference,
                    collection.Call,
                    EquatableArray.From([
                        collection.FieldName,
                        collection.InverseField!,
                        collection.ChildDisplay,
                        map.EntityDisplayName,
                    ])
                )
            );

            return null;
        }

        // A child whose full reference cannot be closed is rejected for its own diagnostic.
        var backReference = inverse.IsKeyOnly
            ? null
            : referenceType.Shape?.TryClose(
                inverse.Facts!,
                inverse.TargetType,
                inverse.IdType,
                inverse.TargetDisplay,
                inverse.IdDisplay,
                out _
            );

        if (backReference is null && !inverse.IsKeyOnly)
        {
            return null;
        }

        return collection with
        {
            InverseColumns = inverse.ColumnNames,
            InverseDeclaringType = inverse.DeclaringType,
            ChildLineage = child.Lineage,
            BackReference = backReference,
            BackReferenceKeyType = inverse.IsKeyOnly ? inverse.KeyFieldType : null,
        };
    }

    /// <summary>
    /// A key-owning collection (ADR-0019) checked against its child: the key column is no column of
    /// the child (TORP0006, TORP0026), the child has no other owner of its key (TORP0063) and the
    /// collection closes no cycle (TORP0031). <see langword="null"/> when it is reported.
    /// </summary>
    private static CollectionMap? KeyOwningCollection(
        CollectionMap collection,
        Subject map,
        ReferenceTarget child,
        Dictionary<string, ReferenceTarget> known,
        Dictionary<string, List<string>> owners,
        List<PipelineDiagnostic> diagnostics
    )
    {
        if (collection.KeyColumns.Count != map.IdentityColumns.Count)
        {
            diagnostics.Add(
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.KeyColumnCountMismatch,
                    collection.Call,
                    EquatableArray.From([
                        collection.FieldName,
                        collection.KeyColumns.Count.ToString(CultureInfo.InvariantCulture),
                        map.EntityDisplayName,
                        map.IdentityColumns.Count.ToString(CultureInfo.InvariantCulture),
                    ])
                )
            );

            return null;
        }

        if (KeyClash(collection, map, child) is { } clash)
        {
            diagnostics.Add(clash);

            return null;
        }

        if (SharedOwner(collection, map, child, known) is { } diagnostic)
        {
            diagnostics.Add(diagnostic);

            return null;
        }

        if (Reaches(map.EntityIdentity, collection.ChildIdentity, known, owners))
        {
            diagnostics.Add(
                PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.ReferenceCycle,
                    collection.Call,
                    EquatableArray.From([
                        $"collection '{collection.FieldName}'",
                        map.EntityDisplayName,
                        collection.ChildDisplay,
                    ])
                )
            );

            return null;
        }

        return collection;
    }

    /// <summary>
    /// The refusal of a key-owning collection whose key column is a column of the child (ADR-0019), or
    /// <see langword="null"/>. A key column that differs from a column of the child only in case is
    /// TORP0026's, because query results are matched ignoring case. A composite key (ADR-0026,
    /// Decision 4) shares a column of the child by the rule a reference does: by exact name, with a
    /// leaf of the child's key (<see cref="ReferenceTarget.LentColumns"/>), and stored as the owner's
    /// key leaf is (<see cref="MappedColumn.StoredType"/>, TORP0114). A column of a plain field or version of the child is
    /// TORP0117; any other column of the child, or any column of a single-column key, is a duplicate
    /// (TORP0006). It is refused when every column is shared, as
    /// nothing would be left to write (TORP0115).
    /// </summary>
    private static PipelineDiagnostic? KeyClash(
        CollectionMap collection,
        Subject map,
        ReferenceTarget child
    )
    {
        var keys = collection.KeyColumns;
        var composite = keys.Count > 1;
        var shared = 0;

        for (var position = 0; position < keys.Count; position++)
        {
            var key = keys[position];

            var clash = child.ColumnNames.FirstOrDefault(name =>
                string.Equals(name, key, StringComparison.OrdinalIgnoreCase)
            );

            if (clash is null)
            {
                continue;
            }

            if (clash != key)
            {
                return Refusal(MappingDiagnostics.ColumnsDifferOnlyInCase, $"'{clash}', '{key}'");
            }

            var lent = child.LentColumns.FirstOrDefault(column => column.ColumnName == key);

            if (composite && lent is null && child.UnlentColumns.Contains(key))
            {
                return Refusal(
                    MappingDiagnostics.SharedColumnNotAKeyLeaf,
                    key,
                    collection.FieldName,
                    $"'{child.Display}'"
                );
            }

            if (!composite || lent is null)
            {
                return Refusal(MappingDiagnostics.DuplicateColumn, key);
            }

            var leaf = map.IdentityColumns[position];

            if (lent.StoredType != leaf.StoredType)
            {
                return Refusal(
                    MappingDiagnostics.SharedColumnTypeMismatch,
                    key,
                    collection.FieldName,
                    lent.StoredType,
                    leaf.StoredType
                );
            }

            shared++;
        }

        return composite && shared == keys.Count
            ? Refusal(MappingDiagnostics.EveryKeyColumnShared, collection.FieldName)
            : null;

        PipelineDiagnostic Refusal(
            Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor,
            params string[] arguments
        ) => PipelineDiagnostic.OfSpan(descriptor, collection.Call, EquatableArray.From(arguments));
    }

    /// <summary>What makes a second member name the owner of the child's key, or <see langword="null"/>: a reference of the child to this entity (or its hierarchy root), another key-owning collection, or multiple key-owning collections in one TPH hierarchy (TORP0159).</summary>
    private static PipelineDiagnostic? SharedOwner(
        CollectionMap collection,
        Subject map,
        ReferenceTarget child,
        Dictionary<string, ReferenceTarget> known
    )
    {
        var mapCanonical = CanonicalIdentity(map.EntityIdentity, known);

        if (
            ReferencesOfRows(child, known)
                .Any(reference => CanonicalIdentity(reference, known) == mapCanonical)
        )
        {
            return PipelineDiagnostic.OfSpan(
                MappingDiagnostics.CollectionKeyChildShared,
                collection.Call,
                EquatableArray.From([
                    collection.FieldName,
                    collection.ChildDisplay,
                    $"a many-to-one reference to '{map.EntityDisplayName}'",
                ])
            );
        }

        if (child.HierarchyRootIdentity is { } rootIdentity)
        {
            var hierarchyOwners = known.Values.Sum(target =>
                target.KeyedChildren.Count(identity =>
                    known.TryGetValue(identity, out var keyed)
                    && keyed.HierarchyRootIdentity == rootIdentity
                )
            );

            if (hierarchyOwners > 1)
            {
                return PipelineDiagnostic.OfSpan(
                    MappingDiagnostics.MultipleKeyOwningEdgesInHierarchy,
                    collection.Call,
                    EquatableArray.From([
                        collection.FieldName,
                        collection.ChildDisplay,
                        child.HierarchyRootDisplay ?? rootIdentity,
                    ])
                );
            }
        }

        var collections = known.Values.Sum(target =>
            target.KeyedChildren.Count(identity => identity == collection.ChildIdentity)
        );

        return collections > 1
            ? PipelineDiagnostic.OfSpan(
                MappingDiagnostics.CollectionKeyChildShared,
                collection.Call,
                EquatableArray.From([
                    collection.FieldName,
                    collection.ChildDisplay,
                    "the child of another key-owning collection",
                ])
            )
            : null;
    }

    /// <summary>
    /// The targets a row of <paramref name="child"/> may reference. In a hierarchy that is what the
    /// child inherits and declares, and what the types below it declare; a sibling's reference is
    /// on no row of the child (ADR-0034, §4.2).
    /// </summary>
    private static IEnumerable<string> ReferencesOfRows(
        ReferenceTarget child,
        Dictionary<string, ReferenceTarget> known
    ) =>
        child.HierarchyRootIdentity is null
            ? child.References
            : known
                .Values.Where(target =>
                    target.Identity == child.Identity || target.Lineage.Contains(child.Identity)
                )
                .SelectMany(target => target.BackReferences)
                .Select(reference => reference.TargetIdentity);

    /// <summary>For each entity (canonicalized to its TPH root when applicable), the entities that own the key of a collection holding it, which it ranks above.</summary>
    private static Dictionary<string, List<string>> KeyOwners(
        Dictionary<string, ReferenceTarget> known
    )
    {
        var owners = new Dictionary<string, List<string>>();

        foreach (var target in known.Values)
        {
            var ownerCanonical = CanonicalIdentity(target.Identity, known);

            foreach (var child in target.KeyedChildren)
            {
                var childCanonical = CanonicalIdentity(child, known);

                if (!owners.TryGetValue(childCanonical, out var list))
                {
                    owners[childCanonical] = list = [];
                }

                list.Add(ownerCanonical);
            }
        }

        return owners;
    }

    private static string CanonicalIdentity(
        string identity,
        Dictionary<string, ReferenceTarget> known
    ) =>
        known.TryGetValue(identity, out var target) && target.HierarchyRootIdentity is { } root
            ? root
            : identity;

    /// <summary>
    /// The foreign key column: the target's identifier column, read and written the same way, with
    /// the name, the nullability and the snapshot type of the reference.
    /// </summary>
    private static MappedColumn KeyColumn(MemberMap member, ReferenceTarget target)
    {
        var placeholder = member.Columns[0];

        return target.IdColumn with
        {
            Source = ColumnSource.Field,
            Name = placeholder.Name,
            FieldName = placeholder.FieldName,
            FieldType = placeholder.FieldType,
            FieldTypeDisplay = placeholder.FieldTypeDisplay,
            NullHandling = placeholder.NullHandling,
            ColumnName = placeholder.ColumnName,
        };
    }

    /// <summary>Whether <paramref name="goal"/> is <paramref name="from"/> or is reachable through references and the owners of key-owning collections.</summary>
    private static bool Reaches(
        string from,
        string goal,
        Dictionary<string, ReferenceTarget> known,
        Dictionary<string, List<string>> owners
    )
    {
        var canonicalGoal = CanonicalIdentity(goal, known);
        var visited = new HashSet<string>();
        var pending = new Stack<string>();

        pending.Push(CanonicalIdentity(from, known));

        while (pending.Count > 0)
        {
            var current = CanonicalIdentity(pending.Pop(), known);

            if (current == canonicalGoal)
            {
                return true;
            }

            if (!visited.Add(current) || !known.TryGetValue(current, out var entity))
            {
                continue;
            }

            foreach (var next in entity.References)
            {
                pending.Push(next);
            }

            if (owners.TryGetValue(current, out var keyOwners))
            {
                foreach (var next in keyOwners)
                {
                    pending.Push(next);
                }
            }
        }

        return false;
    }

    private static void Report(
        List<PipelineDiagnostic> diagnostics,
        Microsoft.CodeAnalysis.DiagnosticDescriptor descriptor,
        ReferenceMap reference,
        params string[] arguments
    ) =>
        diagnostics.Add(
            PipelineDiagnostic.OfSpan(descriptor, reference.Call, EquatableArray.From(arguments))
        );
}
