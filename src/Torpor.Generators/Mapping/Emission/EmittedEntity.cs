using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// One class as generated code reads and writes it: its members at their shape ordinals, in ordinal
/// order. A flat mapping has one; a table-per-hierarchy mapping has one per concrete type, plus the
/// root's own members, which hold the key, the version and the tenant of every one of them.
/// </summary>
internal sealed class EmittedEntity
{
    public EmittedEntity(EntityMap map, string entityType, IEnumerable<MemberEmission> members)
    {
        Map = map;
        EntityType = entityType;
        Members = members.OrderBy(member => member.FirstOrdinal).ToList();
        Identity = Members.Single(member => member.Map.IsIdentity);
        Version = VersionColumnOf();
    }

    /// <summary>The mapping that owns the table: the flat mapping, or the root of the hierarchy.</summary>
    public EntityMap Map { get; }

    /// <summary>The class, as generated code names it.</summary>
    public string EntityType { get; }

    /// <summary>The table, as the messages of generated code name it.</summary>
    public string Table => Map.Table.Display;

    public IReadOnlyList<MemberEmission> Members { get; }

    public MemberEmission Identity { get; }

    /// <summary>The version column, or <see langword="null"/> for an unversioned entity.</summary>
    public BoundColumn? Version { get; }

    /// <summary>Every column with its value expression and ordinal, in ordinal order.</summary>
    public IEnumerable<BoundColumn> Columns => Members.SelectMany(member => member.Columns);

    /// <summary>The columns an <c>UPDATE</c> may set: none of the key, the version or the tenant.</summary>
    public IEnumerable<BoundColumn> UpdatableColumns => Columns.Where(IsUpdatable);

    /// <summary>Whether a full checked update of several rows can be bound as column arrays.</summary>
    public bool SupportsUpdateSlices
    {
        get
        {
            if (!Map.IsMutable)
            {
                return false;
            }

            var updatable = UpdatableColumns.ToList();

            if (updatable.Count == 0 && Version is null)
            {
                return false;
            }

            return updatable.All(column => column.Map.SupportsColumnSlice)
                && Identity.Columns.All(key => key.Map.SupportsColumnSlice)
                && (Version is not { } version || version.Map.SupportsColumnSlice);
        }
    }

    /// <summary>The single entity of a flat mapping.</summary>
    public static EmittedEntity Flat(EntityMap map) =>
        new(
            map,
            map.EntityType,
            map.Members.Select(member => new MemberEmission(
                member,
                MemberWriter.For(member, map),
                map.PhysicalOrdinalOf(member)
            ))
        );

    public bool IsGeneratedVersion(BoundColumn column) =>
        Version is { IsGenerated: true } generated && generated.Ordinal == column.Ordinal;

    private bool IsUpdatable(BoundColumn column) =>
        !Identity.Columns.Any(key => column.Ordinal == key.Ordinal)
        && Version?.Ordinal != column.Ordinal
        && !(Map.Tenant is { } tenant && column.Map == tenant.Columns[0]);

    private BoundColumn? VersionColumnOf() =>
        Columns
            .FirstOrDefault(column =>
                Map.Version is { } version && column.Map == version.Columns[0]
            )
            ?.WithGeneration(Map.Version!.IsGeneratedVersion);
}
