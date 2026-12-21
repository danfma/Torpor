using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Enums;

namespace Torpor.Npgsql.Scenarios.ElementCollections;

public readonly record struct TagCode
{
    private TagCode(string value) => Value = value;

    public string Value { get; }

    public static TagCode From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return new TagCode(value);
    }

    public static string ToProvider(TagCode code) => code.Value.ToUpperInvariant();

    public static TagCode FromProvider(string raw) => From(raw);
}

public enum TicketLabel
{
    Urgent = 1,
    Billing = 2,
    Escalated = 3,
}

public enum TicketRegion
{
    North = 1,
    South = 2,
}

public readonly record struct Allocation(string AccountCode, decimal Amount, string? Note);

public readonly record struct CompositeTicketKey(TicketRegion Region, int Number);

public sealed class Ticket(Guid id, string title, int version = 1)
{
    internal IList<string> _tags = [];
    internal IList<string> _notes = [];
    internal IList<TagCode> _codes = [];
    internal IList<TicketLabel> _stringFlags = [];
    internal IList<TicketLabel> _nativeFlags = [];
    internal IList<Allocation> _allocations = [];
    internal IList<int> _scores = [];

    public Guid Id { get; } = id;

    public string Title { get; set; } = title;

    public int Version { get; set; } = version;

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }

    public IList<string> Notes
    {
        get => _notes;
        set => _notes = value;
    }

    public IList<TagCode> Codes
    {
        get => _codes;
        set => _codes = value;
    }

    public IList<TicketLabel> StringFlags
    {
        get => _stringFlags;
        set => _stringFlags = value;
    }

    public IList<TicketLabel> NativeFlags
    {
        get => _nativeFlags;
        set => _nativeFlags = value;
    }

    public IList<Allocation> Allocations
    {
        get => _allocations;
        set => _allocations = value;
    }

    public IList<int> Scores
    {
        get => _scores;
        set => _scores = value;
    }
}

public sealed class XminTicket(Guid id, string title, uint rowVersion = 0)
{
    internal IList<string> _tags = [];

    public Guid Id { get; } = id;

    public string Title { get; set; } = title;

    public uint RowVersion { get; set; } = rowVersion;

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }
}

public sealed class TenantTicket(Guid id, Guid tenantId, string title)
{
    internal IList<string> _tags = [];

    public Guid Id { get; } = id;

    public Guid TenantId { get; set; } = tenantId;

    public string Title { get; set; } = title;

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }
}

public sealed class CompositeEnumTicket(CompositeTicketKey id, string title)
{
    internal IList<string> _tags = [];

    public CompositeTicketKey Id { get; } = id;

    public string Title { get; set; } = title;

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }
}

internal static class ElementCollectionCatalog
{
    public const string EnumSchema = "ec_enums";
    public const string FlagType = "ec_enums.ticket_flag";
    public const string RegionType = "ec_enums.ticket_region";

    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<TicketPersistence, Ticket, Guid, TicketSnapshot>();
        catalog.Add<XminTicketPersistence, XminTicket, Guid, XminTicketSnapshot>();
        catalog.Add<
            CompositeEnumTicketPersistence,
            CompositeEnumTicket,
            CompositeTicketKey,
            CompositeEnumTicketSnapshot
        >();

        catalog.AddEnumColumn(
            NativeEnumColumn.Of(
                schema: null,
                "ec_ticket_native_flags",
                "flag",
                FlagType,
                "Urgent",
                "Billing",
                "Escalated"
            )
        );
    }

    /// <summary>Registers the tenant-scoped ticket entity used under <c>TenantIsolation.Column</c>.</summary>
    public static void AddTenantTo(MappingCatalog catalog) =>
        catalog.Add<TenantTicketPersistence, TenantTicket, Guid, TenantTicketSnapshot>();

    /// <summary>
    /// Registers the same entities with an unqualified native enum type name so isolated
    /// schema-validation tests resolve <c>ticket_flag</c> via <c>Search Path</c> without mutating
    /// the shared <c>ec_enums</c> schema.
    /// </summary>
    public static void AddSchemaValidationTo(MappingCatalog catalog)
    {
        catalog.Add<TicketPersistence, Ticket, Guid, TicketSnapshot>();
        catalog.Add<XminTicketPersistence, XminTicket, Guid, XminTicketSnapshot>();
        catalog.Add<TenantTicketPersistence, TenantTicket, Guid, TenantTicketSnapshot>();
        catalog.Add<
            CompositeEnumTicketPersistence,
            CompositeEnumTicket,
            CompositeTicketKey,
            CompositeEnumTicketSnapshot
        >();

        catalog.AddEnumColumn(
            NativeEnumColumn.Of(
                schema: null,
                "ec_ticket_native_flags",
                "flag",
                "ticket_flag",
                "Urgent",
                "Billing",
                "Escalated"
            )
        );
    }

    public static string FlagToLabel(TicketLabel flag) =>
        flag switch
        {
            TicketLabel.Urgent => "Urgent",
            TicketLabel.Billing => "Billing",
            TicketLabel.Escalated => "Escalated",
            _ => throw new ArgumentOutOfRangeException(nameof(flag)),
        };

    public static TicketLabel LabelToFlag(string label) =>
        label switch
        {
            "Urgent" => TicketLabel.Urgent,
            "Billing" => TicketLabel.Billing,
            "Escalated" => TicketLabel.Escalated,
            _ => throw new ArgumentException($"Unknown flag label '{label}'."),
        };

    public static string RegionToLabel(TicketRegion region) =>
        region switch
        {
            TicketRegion.North => "North",
            TicketRegion.South => "South",
            _ => throw new ArgumentOutOfRangeException(nameof(region)),
        };

    public static TicketRegion LabelToRegion(string label) =>
        label switch
        {
            "North" => TicketRegion.North,
            "South" => TicketRegion.South,
            _ => throw new ArgumentException($"Unknown region label '{label}'."),
        };
}

internal readonly record struct TicketSnapshot(string Title);

internal readonly record struct XminTicketSnapshot(string Title);

internal readonly record struct TenantTicketSnapshot(string Title);

internal readonly record struct CompositeEnumTicketSnapshot(string Title);

internal sealed class TicketPersistence : IEntityPersistence<Ticket, Guid, TicketSnapshot>
{
    private static readonly EntityShape CachedShape = EntityShape.Create(
        TableName.From("ec_tickets"),
        ["id", "title", "version"],
        ["id"],
        versionColumn: "version",
        tenantColumn: null,
        tenantProviderType: null
    );

    private static readonly ColumnDefinition[] CachedDefinitions =
    [
        new("id", typeof(Guid), isNullable: false),
        new("title", typeof(string), isNullable: false),
        new("version", typeof(int), isNullable: false),
    ];

    private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
        [],
        [],
        [
            new ElementCollectionEdge<Ticket, string>(
                TableName.From("ec_ticket_tags"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                nameof(Ticket.Tags),
                BatchSize.From(8),
                static t => t.Tags,
                static (r, o) => r.GetString(o[0]),
                static (v, s) => s.Add(v),
                optimisticLock: true
            ),
            new ElementCollectionEdge<Ticket, string>(
                TableName.From("ec_ticket_notes"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("note", typeof(string), isNullable: false)],
                nameof(Ticket.Notes),
                BatchSize.One,
                static t => t.Notes,
                static (r, o) => r.GetString(o[0]),
                static (v, s) => s.Add(v),
                optimisticLock: false
            ),
            new ElementCollectionEdge<Ticket, TagCode>(
                TableName.From("ec_ticket_codes"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("code", typeof(string), isNullable: false)],
                nameof(Ticket.Codes),
                BatchSize.One,
                static t => t.Codes,
                static (r, o) => TagCode.FromProvider(r.GetString(o[0])),
                static (v, s) => s.Add(TagCode.ToProvider(v))
            ),
            new ElementCollectionEdge<Ticket, TicketLabel>(
                TableName.From("ec_ticket_string_flags"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("flag", typeof(string), isNullable: false)],
                nameof(Ticket.StringFlags),
                BatchSize.One,
                static t => t.StringFlags,
                static (r, o) => ElementCollectionCatalog.LabelToFlag(r.GetString(o[0])),
                static (v, s) => s.Add(ElementCollectionCatalog.FlagToLabel(v))
            ),
            new ElementCollectionEdge<Ticket, TicketLabel>(
                TableName.From("ec_ticket_native_flags"),
                KeyColumns.Of("ticket_id"),
                [
                    new ColumnDefinition(
                        "flag",
                        typeof(string),
                        isNullable: false,
                        ElementCollectionCatalog.FlagType
                    ),
                ],
                nameof(Ticket.NativeFlags),
                BatchSize.One,
                static t => t.NativeFlags,
                static (r, o) => ElementCollectionCatalog.LabelToFlag(r.GetString(o[0])),
                static (v, s) =>
                    s.AddWithDatabaseType(
                        ElementCollectionCatalog.FlagToLabel(v),
                        ElementCollectionCatalog.FlagType
                    )
            ),
            new ElementCollectionEdge<Ticket, Allocation>(
                TableName.From("ec_ticket_allocations"),
                KeyColumns.Of("ticket_id"),
                [
                    new ColumnDefinition("account_code", typeof(string), isNullable: false),
                    new ColumnDefinition("amount", typeof(decimal), isNullable: false),
                    new ColumnDefinition("note", typeof(string), isNullable: true),
                ],
                nameof(Ticket.Allocations),
                BatchSize.One,
                static t => t.Allocations,
                static (r, o) =>
                    new Allocation(
                        r.GetString(o[0]),
                        r.GetDecimal(o[1]),
                        r.IsDBNull(o[2]) ? null : r.GetString(o[2])
                    ),
                static (v, s) =>
                {
                    s.Add(v.AccountCode);
                    s.Add(v.Amount);

                    if (v.Note is null)
                    {
                        s.AddNull<string>();
                    }
                    else
                    {
                        s.Add(v.Note);
                    }
                }
            ),
            new ElementCollectionEdge<Ticket, int>(
                TableName.From("ec_ticket_scores"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("score", typeof(int), isNullable: false)],
                nameof(Ticket.Scores),
                BatchSize.One,
                static t => t.Scores,
                static (r, o) => r.GetInt32(o[0]),
                static (v, s) => s.Add(v)
            ),
        ]
    );

    public static ElementCollectionAssociation<Ticket, string> TagsAssociation { get; } =
        ElementCollectionAssociation<Ticket, string>.Generated(CachedShape, 0, nameof(Ticket.Tags));

    public static ElementCollectionAssociation<Ticket, int> ScoresAssociation { get; } =
        ElementCollectionAssociation<Ticket, int>.Generated(CachedShape, 6, nameof(Ticket.Scores));

    public static EntityShape Shape => CachedShape;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => CachedDefinitions;

    public static EntityAssociations Associations => CachedAssociations;

    public static void EnsureTenant(
        Ticket entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(Ticket entity, Guid tenant) { }

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

    public static Ticket Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
        where TColumns : struct, IColumnMap =>
        new(id, reader.GetString(columns[1]), reader.GetInt32(columns[2]));

    public static void Refresh<TColumns>(Ticket entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        entity.Title = reader.GetString(columns[1]);
        entity.Version = reader.GetInt32(columns[2]);
    }

    public static void RefreshVersion<TColumns>(
        Ticket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => entity.Version = reader.GetInt32(columns[2]);

    public static TicketSnapshot Capture(Ticket entity) => new(entity.Title);

    public static Guid IdOf(Ticket entity) => entity.Id;

    public static ColumnSet Changes(Ticket entity, in TicketSnapshot snapshot) =>
        string.Equals(entity.Title, snapshot.Title, StringComparison.Ordinal)
            ? default
            : default(ColumnSet).With(1);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(Ticket entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(entity.Title);
        sink.Add(entity.Version);
    }

    public static void BindUpdate(
        Ticket entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        if (changes.Contains(1))
        {
            sink.Add(entity.Title);
        }

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version + 1);
        }

        sink.Add(entity.Id);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version);
        }
    }

    public static void BindVersion(Ticket entity, ParameterSink sink) => sink.Add(entity.Version);

    public static bool MatchesRowVersion<TColumns>(
        Ticket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => entity.Version == reader.GetInt32(columns[2]);

    public static void AdvanceVersion(Ticket entity) => entity.Version++;

    public static void AcceptGeneratedVersion(Ticket entity, uint version) { }

    public static void AcceptInsertedVersion(Ticket entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(Ticket entity, AssociationLoaders loaders, EntityOrigin origin)
    {
        CollectionAttachment.EnsureElementAdoptable(
            entity.Tags,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.Notes,
            entity,
            loaders.ElementCollection<string>(1),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.Codes,
            entity,
            loaders.ElementCollection<TagCode>(2),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.StringFlags,
            entity,
            loaders.ElementCollection<TicketLabel>(3),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.NativeFlags,
            entity,
            loaders.ElementCollection<TicketLabel>(4),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.Allocations,
            entity,
            loaders.ElementCollection<Allocation>(5),
            origin
        );
        CollectionAttachment.EnsureElementAdoptable(
            entity.Scores,
            entity,
            loaders.ElementCollection<int>(6),
            origin
        );

        CollectionAttachment.AttachElement(
            ref entity._tags,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._notes,
            entity,
            loaders.ElementCollection<string>(1),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._codes,
            entity,
            loaders.ElementCollection<TagCode>(2),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._stringFlags,
            entity,
            loaders.ElementCollection<TicketLabel>(3),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._nativeFlags,
            entity,
            loaders.ElementCollection<TicketLabel>(4),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._allocations,
            entity,
            loaders.ElementCollection<Allocation>(5),
            origin
        );
        CollectionAttachment.AttachElement(
            ref entity._scores,
            entity,
            loaders.ElementCollection<int>(6),
            origin
        );
    }

    public static void CascadeCollections(Ticket entity, CollectionCascade cascade)
    {
        cascade.VisitElement(0, ref entity._tags, entity.Id);
        cascade.VisitElement(1, ref entity._notes, entity.Id);
        cascade.VisitElement(2, ref entity._codes, entity.Id);
        cascade.VisitElement(3, ref entity._stringFlags, entity.Id);
        cascade.VisitElement(4, ref entity._nativeFlags, entity.Id);
        cascade.VisitElement(5, ref entity._allocations, entity.Id);
        cascade.VisitElement(6, ref entity._scores, entity.Id);
    }

    public static void Verify() { }
}

internal sealed class XminTicketPersistence
    : IEntityPersistence<XminTicket, Guid, XminTicketSnapshot>
{
    private static readonly EntityShape CachedShape = EntityShape.Create(
        TableName.From("ec_xmin_tickets"),
        ["id", "title", "xmin"],
        ["id"],
        versionColumn: "xmin",
        tenantColumn: null,
        tenantProviderType: null,
        versionGenerated: true
    );

    private static readonly ColumnDefinition[] CachedDefinitions =
    [
        new("id", typeof(Guid), isNullable: false),
        new("title", typeof(string), isNullable: false),
        new("xmin", typeof(uint), isNullable: false),
    ];

    private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
        [],
        [],
        [
            new ElementCollectionEdge<XminTicket, string>(
                TableName.From("ec_xmin_ticket_tags"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                nameof(XminTicket.Tags),
                BatchSize.One,
                static t => t.Tags,
                static (r, o) => r.GetString(o[0]),
                static (v, s) => s.Add(v),
                optimisticLock: true
            ),
        ]
    );

    public static EntityShape Shape => CachedShape;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => CachedDefinitions;

    public static EntityAssociations Associations => CachedAssociations;

    public static void EnsureTenant(
        XminTicket entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(XminTicket entity, Guid tenant) { }

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

    public static XminTicket Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
        where TColumns : struct, IColumnMap =>
        new(id, reader.GetString(columns[1]), reader.GetFieldValue<uint>(columns[2]));

    public static void Refresh<TColumns>(XminTicket entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        entity.Title = reader.GetString(columns[1]);
        entity.RowVersion = reader.GetFieldValue<uint>(columns[2]);
    }

    public static void RefreshVersion<TColumns>(
        XminTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.RowVersion = reader.GetFieldValue<uint>(columns[2]);

    public static XminTicketSnapshot Capture(XminTicket entity) => new(entity.Title);

    public static Guid IdOf(XminTicket entity) => entity.Id;

    public static ColumnSet Changes(XminTicket entity, in XminTicketSnapshot snapshot) =>
        string.Equals(entity.Title, snapshot.Title, StringComparison.Ordinal)
            ? default
            : default(ColumnSet).With(1);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(XminTicket entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(entity.Title);
    }

    public static void BindUpdate(
        XminTicket entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        if (changes.Contains(1))
        {
            sink.Add(entity.Title);
        }

        sink.Add(entity.Id);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.RowVersion);
        }
    }

    public static void BindVersion(XminTicket entity, ParameterSink sink) =>
        sink.Add(entity.RowVersion);

    public static bool MatchesRowVersion<TColumns>(
        XminTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.RowVersion == reader.GetFieldValue<uint>(columns[2]);

    public static void AdvanceVersion(XminTicket entity) { }

    public static void AcceptGeneratedVersion(XminTicket entity, uint version) =>
        entity.RowVersion = version;

    public static void AcceptInsertedVersion(XminTicket entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        XminTicket entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) =>
        CollectionAttachment.AttachElement(
            ref entity._tags,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );

    public static void CascadeCollections(XminTicket entity, CollectionCascade cascade) =>
        cascade.VisitElement(0, ref entity._tags, entity.Id);

    public static void Verify() { }
}

internal sealed class TenantTicketPersistence
    : IEntityPersistence<TenantTicket, Guid, TenantTicketSnapshot>
{
    private static readonly EntityShape CachedShape = EntityShape.Create(
        TableName.From("ec_tenant_tickets"),
        ["id", "tenant_id", "title"],
        ["id"],
        versionColumn: null,
        tenantColumn: "tenant_id",
        tenantProviderType: typeof(Guid)
    );

    private static readonly ColumnDefinition[] CachedDefinitions =
    [
        new("id", typeof(Guid), isNullable: false),
        new("tenant_id", typeof(Guid), isNullable: false),
        new("title", typeof(string), isNullable: false),
    ];

    private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
        [],
        [],
        [
            new ElementCollectionEdge<TenantTicket, string>(
                TableName.From("ec_tenant_ticket_tags"),
                KeyColumns.Of("ticket_id"),
                [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                nameof(TenantTicket.Tags),
                BatchSize.One,
                static t => t.Tags,
                static (r, o) => r.GetString(o[0]),
                static (v, s) => s.Add(v),
                optimisticLock: false
            ),
        ]
    );

    public static EntityShape Shape => CachedShape;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => CachedDefinitions;

    public static EntityAssociations Associations => CachedAssociations;

    public static void EnsureTenant(
        TenantTicket entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    )
    {
        if (entity.TenantId == tenant)
        {
            return;
        }

        if (entity.TenantId == Guid.Empty && assignment == TenantAssignment.AcceptUnset)
        {
            return;
        }

        throw new TenantMismatchException(typeof(TenantTicket), entity.Id, operation);
    }

    public static void FillTenant(TenantTicket entity, Guid tenant)
    {
        if (entity.TenantId == Guid.Empty)
        {
            entity.TenantId = tenant;
        }
    }

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

    public static TenantTicket Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
        where TColumns : struct, IColumnMap =>
        new(id, reader.GetGuid(columns[1]), reader.GetString(columns[2]));

    public static void Refresh<TColumns>(TenantTicket entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        entity.TenantId = reader.GetGuid(columns[1]);
        entity.Title = reader.GetString(columns[2]);
    }

    public static void RefreshVersion<TColumns>(
        TenantTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => throw new InvalidOperationException();

    public static TenantTicketSnapshot Capture(TenantTicket entity) => new(entity.Title);

    public static Guid IdOf(TenantTicket entity) => entity.Id;

    public static ColumnSet Changes(TenantTicket entity, in TenantTicketSnapshot snapshot) =>
        string.Equals(entity.Title, snapshot.Title, StringComparison.Ordinal)
            ? default
            : default(ColumnSet).With(2);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(TenantTicket entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(entity.TenantId);
        sink.Add(entity.Title);
    }

    public static void BindUpdate(
        TenantTicket entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        if (changes.Contains(2))
        {
            sink.Add(entity.Title);
        }

        sink.Add(entity.Id);
    }

    public static void BindVersion(TenantTicket entity, ParameterSink sink) { }

    public static bool MatchesRowVersion<TColumns>(
        TenantTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(TenantTicket entity) { }

    public static void AcceptGeneratedVersion(TenantTicket entity, uint version) { }

    public static void AcceptInsertedVersion(TenantTicket entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        TenantTicket entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) =>
        CollectionAttachment.AttachElement(
            ref entity._tags,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );

    public static void CascadeCollections(TenantTicket entity, CollectionCascade cascade) =>
        cascade.VisitElement(0, ref entity._tags, entity.Id);

    public static void Verify() { }
}

internal sealed class CompositeEnumTicketPersistence
    : IEntityPersistence<CompositeEnumTicket, CompositeTicketKey, CompositeEnumTicketSnapshot>
{
    private static readonly EntityShape CachedShape = EntityShape.Create(
        TableName.From("ec_comp_tickets"),
        ["region", "number", "title"],
        ["region", "number"]
    );

    private static readonly ColumnDefinition[] CachedDefinitions =
    [
        new("region", typeof(string), isNullable: false, ElementCollectionCatalog.RegionType),
        new("number", typeof(int), isNullable: false),
        new("title", typeof(string), isNullable: false),
    ];

    private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
        [],
        [],
        [
            new ElementCollectionEdge<CompositeEnumTicket, string>(
                TableName.From("ec_comp_ticket_tags"),
                KeyColumns.Of(["region", "number"]),
                [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                nameof(CompositeEnumTicket.Tags),
                BatchSize.From(8),
                static t => t.Tags,
                static (r, o) => r.GetString(o[0]),
                static (v, s) => s.Add(v),
                optimisticLock: false
            ),
        ]
    );

    public static ElementCollectionAssociation<
        CompositeEnumTicket,
        string
    > TagsAssociation { get; } =
        ElementCollectionAssociation<CompositeEnumTicket, string>.Generated(
            CachedShape,
            0,
            nameof(CompositeEnumTicket.Tags)
        );

    public static EntityShape Shape => CachedShape;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions => CachedDefinitions;

    public static EntityAssociations Associations => CachedAssociations;

    public static void EnsureTenant(
        CompositeEnumTicket entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(CompositeEnumTicket entity, Guid tenant) { }

    public static CompositeTicketKey ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        new(
            ElementCollectionCatalog.LabelToRegion(reader.GetString(columns[0])),
            reader.GetInt32(columns[1])
        );

    public static CompositeEnumTicket Hydrate<TColumns>(
        DbDataReader reader,
        TColumns columns,
        CompositeTicketKey id
    )
        where TColumns : struct, IColumnMap => new(id, reader.GetString(columns[2]));

    public static void Refresh<TColumns>(
        CompositeEnumTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => entity.Title = reader.GetString(columns[2]);

    public static void RefreshVersion<TColumns>(
        CompositeEnumTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => throw new InvalidOperationException();

    public static CompositeEnumTicketSnapshot Capture(CompositeEnumTicket entity) =>
        new(entity.Title);

    public static CompositeTicketKey IdOf(CompositeEnumTicket entity) => entity.Id;

    public static ColumnSet Changes(
        CompositeEnumTicket entity,
        in CompositeEnumTicketSnapshot snapshot
    ) =>
        string.Equals(entity.Title, snapshot.Title, StringComparison.Ordinal)
            ? default
            : default(ColumnSet).With(2);

    public static void BindId(CompositeTicketKey id, ParameterSink sink)
    {
        sink.AddWithDatabaseType(
            ElementCollectionCatalog.RegionToLabel(id.Region),
            ElementCollectionCatalog.RegionType
        );
        sink.Add(id.Number);
    }

    public static void BindInsert(CompositeEnumTicket entity, ParameterSink sink)
    {
        BindId(entity.Id, sink);
        sink.Add(entity.Title);
    }

    public static void BindUpdate(
        CompositeEnumTicket entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        if (changes.Contains(2))
        {
            sink.Add(entity.Title);
        }

        BindId(entity.Id, sink);
    }

    public static void BindVersion(CompositeEnumTicket entity, ParameterSink sink) { }

    public static bool MatchesRowVersion<TColumns>(
        CompositeEnumTicket entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(CompositeEnumTicket entity) { }

    public static void AcceptGeneratedVersion(CompositeEnumTicket entity, uint version) { }

    public static void AcceptInsertedVersion(CompositeEnumTicket entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        CompositeEnumTicket entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) =>
        CollectionAttachment.AttachElement(
            ref entity._tags,
            entity,
            loaders.ElementCollection<string>(0),
            origin
        );

    public static void CascadeCollections(CompositeEnumTicket entity, CollectionCascade cascade) =>
        cascade.VisitElement(0, ref entity._tags, entity.Id);

    public static void Verify() { }
}
