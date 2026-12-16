using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// A scripted database of folios, their leaves and their binders, and of immutable notices and
/// their tags, for the read-only tests (ADR-0032): every read answers from the rows a test put in,
/// filtered by the keys the statement bound, a count answers the number of folios and a select of
/// their ids answers the ids, and every statement's text is kept in order.
/// </summary>
internal sealed class ReadOnlyWorld
{
    private readonly SortedDictionary<int, FolioRow> _folios = [];
    private readonly SortedDictionary<int, LeafRow> _leaves = [];
    private readonly SortedDictionary<int, string> _binders = [];
    private readonly SortedDictionary<int, NoticeRow> _notices = [];
    private readonly SortedDictionary<int, TagRow> _tags = [];
    private readonly SortedDictionary<int, string> _crates = [];
    private readonly SortedDictionary<int, ParcelRow> _parcels = [];

    public ReadOnlyWorld()
    {
        Driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = Affect };

        Factory = SessionFactory.Create(
            new DatabaseProvider(PostgreSqlDialect.Instance, Binder, new ScriptedDataSource(Driver))
            {
                WriteBatching = WriteBatching.None,
            },
            static catalog =>
            {
                catalog.Add<
                    CountingPersistence<FolioPersistence, Folio, int, FolioSnapshot>,
                    Folio,
                    int,
                    FolioSnapshot
                >();
                catalog.Add<LeafPersistence, Leaf, int, LeafSnapshot>();
                catalog.Add<BinderPersistence, Binder, int, BinderSnapshot>();
                catalog.Add<CratePersistence, Crate, int, CrateSnapshot>();
                catalog.Add<ParcelPersistence, Parcel, int, ParcelSnapshot>();
                catalog.Add<
                    CountingPersistence<NoticePersistence, Notice, int, NoticeSnapshot>,
                    Notice,
                    int,
                    NoticeSnapshot
                >();
                catalog.Add<NoticeTagPersistence, NoticeTag, int, NoticeTagSnapshot>();
            }
        );
    }

    public ScriptedDriver Driver { get; }

    public RecordingBinder Binder { get; } = new();

    public SessionFactory Factory { get; }

    /// <summary>Gets the text of every statement executed, reads and writes, in order.</summary>
    public List<string> Texts { get; } = [];

    /// <summary>Gets the text of every write executed, in order.</summary>
    public List<string> Writes { get; } = [];

    /// <summary>Gets or sets the number of rows each write reports as affected.</summary>
    public int Affected { get; set; } = 1;

    /// <summary>Puts a folio row in, or replaces it; a null title makes its hydration throw.</summary>
    public ReadOnlyWorld WithFolio(int id, string? title, int version = 1, int? binder = null)
    {
        _folios[id] = new FolioRow(title, version, binder);

        return this;
    }

    /// <summary>Puts a leaf row of a folio in.</summary>
    public ReadOnlyWorld WithLeaf(int id, int folio, string text = "leaf")
    {
        _leaves[id] = new LeafRow(folio, text);

        return this;
    }

    /// <summary>Takes a leaf row out.</summary>
    public ReadOnlyWorld WithoutLeaf(int id)
    {
        _leaves.Remove(id);

        return this;
    }

    /// <summary>Puts a binder row in.</summary>
    public ReadOnlyWorld WithBinder(int id, string name)
    {
        _binders[id] = name;

        return this;
    }

    /// <summary>Puts a crate row in.</summary>
    public ReadOnlyWorld WithCrate(int id, string label)
    {
        _crates[id] = label;

        return this;
    }

    /// <summary>Puts a parcel row of a crate in.</summary>
    public ReadOnlyWorld WithParcel(int id, int crate, string label = "parcel")
    {
        _parcels[id] = new ParcelRow(crate, label);

        return this;
    }

    /// <summary>Puts a row of the immutable notices in.</summary>
    public ReadOnlyWorld WithNotice(int id, string text, int version = 1)
    {
        _notices[id] = new NoticeRow(text, version);

        return this;
    }

    /// <summary>Puts a tag row of a notice in.</summary>
    public ReadOnlyWorld WithTag(int id, int notice, string label = "tag")
    {
        _tags[id] = new TagRow(notice, label);

        return this;
    }

    /// <summary>Gets the writes whose text starts with the statement's verb and table.</summary>
    public List<string> WritesTo(string verb, string table) =>
        Writes
            .Where(text =>
                text.StartsWith(verb, StringComparison.Ordinal)
                && text.Contains($"\"{table}\"", StringComparison.Ordinal)
            )
            .ToList();

    private int Affect(DbCommand command)
    {
        Texts.Add(command.CommandText);
        Writes.Add(command.CommandText);

        return Affected;
    }

    private DataTableReader Read(DbCommand command)
    {
        var text = command.CommandText;

        Texts.Add(text);

        if (text.Contains("COUNT(*)", StringComparison.OrdinalIgnoreCase))
        {
            return CountOf(_folios.Count);
        }

        // The verification of a folio's lock binds the tracked id, then the version the instance
        // holds: the row answers only while it holds that version.
        if (
            text.StartsWith("SELECT \"id\" FROM \"folios\"", StringComparison.Ordinal)
            && text.Contains("\"version\" = $2", StringComparison.Ordinal)
        )
        {
            return FolioOfVersion(LastKeys(2));
        }

        if (text.StartsWith("SELECT \"id\" FROM \"folios\"", StringComparison.Ordinal))
        {
            return FolioIds();
        }

        if (text.Contains("\"notice_tags\"", StringComparison.Ordinal))
        {
            return text.Contains("\"notice_id\" =", StringComparison.Ordinal)
                ? TagsOf(BoundKeys(text, "notice_id"), static (_, row) => row.Notice)
                : TagsOf(BoundKeys(text, "id"), static (id, _) => id);
        }

        if (text.Contains("\"notices\"", StringComparison.Ordinal))
        {
            return NoticesOf(
                text.Contains("\"id\" = $1", StringComparison.Ordinal) ? [LastKey()] : null
            );
        }

        if (text.Contains("\"leaves\"", StringComparison.Ordinal))
        {
            return text.Contains("\"folio_id\" =", StringComparison.Ordinal)
                ? Leaves(BoundKeys(text, "folio_id"), static (_, row) => row.Folio)
                : Leaves(BoundKeys(text, "id"), static (id, _) => id);
        }

        if (text.Contains("\"binders\"", StringComparison.Ordinal))
        {
            return BindersOf(BoundKeys(text, "id"));
        }

        if (text.Contains("\"parcels\"", StringComparison.Ordinal))
        {
            return text.Contains("\"crate_id\" =", StringComparison.Ordinal)
                ? ParcelsOf(BoundKeys(text, "crate_id"), static (_, row) => row.Crate)
                : ParcelsOf(BoundKeys(text, "id"), static (id, _) => id);
        }

        if (text.Contains("\"crates\"", StringComparison.Ordinal))
        {
            return CratesOf(BoundKeys(text, "id"));
        }

        return FoliosOf(
            text.Contains("\"id\" = $1", StringComparison.Ordinal) ? [LastKey()] : null
        );
    }

    private DataTableReader FolioOfVersion(int[] idAndVersion)
    {
        var id = idAndVersion[0];
        var version = idAndVersion[1];

        return FoliosOf(_folios.TryGetValue(id, out var row) && row.Version == version ? [id] : []);
    }

    private static DataTableReader CountOf(long count)
    {
        var table = new DataTable();

        table.Columns.Add("count", typeof(long));
        table.Rows.Add(count);

        return table.CreateDataReader();
    }

    private DataTableReader FolioIds()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));

        foreach (var id in _folios.Keys)
        {
            table.Rows.Add(id);
        }

        return table.CreateDataReader();
    }

    private DataTableReader FoliosOf(int[]? keys)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("title", typeof(string));
        table.Columns.Add("version", typeof(int));
        table.Columns.Add("binder_id", typeof(int));

        foreach (var (id, row) in _folios)
        {
            if (keys is null || keys.Contains(id))
            {
                table.Rows.Add(
                    id,
                    (object?)row.Title ?? DBNull.Value,
                    row.Version,
                    Nullable(row.Binder)
                );
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader Leaves(int[] keys, Func<int, LeafRow, int> keyOf)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("text", typeof(string));
        table.Columns.Add("folio_id", typeof(int));

        foreach (var (id, row) in _leaves)
        {
            if (keys.Contains(keyOf(id, row)))
            {
                table.Rows.Add(id, row.Text, row.Folio);
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader NoticesOf(int[]? keys)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("text", typeof(string));
        table.Columns.Add("version", typeof(int));

        foreach (var (id, row) in _notices)
        {
            if (keys is null || keys.Contains(id))
            {
                table.Rows.Add(id, row.Text, row.Version);
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader TagsOf(int[] keys, Func<int, TagRow, int> keyOf)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("label", typeof(string));
        table.Columns.Add("notice_id", typeof(int));

        foreach (var (id, row) in _tags)
        {
            if (keys.Contains(keyOf(id, row)))
            {
                table.Rows.Add(id, row.Label, row.Notice);
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader CratesOf(int[] keys)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("label", typeof(string));

        foreach (var (id, label) in _crates)
        {
            if (keys.Contains(id))
            {
                table.Rows.Add(id, label);
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader ParcelsOf(int[] keys, Func<int, ParcelRow, int> keyOf)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("label", typeof(string));
        table.Columns.Add("crate_id", typeof(int));

        foreach (var (id, row) in _parcels)
        {
            if (keys.Contains(keyOf(id, row)))
            {
                table.Rows.Add(id, row.Label, row.Crate);
            }
        }

        return table.CreateDataReader();
    }

    private DataTableReader BindersOf(int[] keys)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("name", typeof(string));

        foreach (var (id, name) in _binders)
        {
            if (keys.Contains(id))
            {
                table.Rows.Add(id, name);
            }
        }

        return table.CreateDataReader();
    }

    /// <summary>
    /// The keys a statement bound for its column: the last array when it compares with
    /// <c>ANY</c>, otherwise the last integer.
    /// </summary>
    private int[] BoundKeys(string text, string column) =>
        text.Contains($"\"{column}\" = ANY(", StringComparison.Ordinal) ? LastArray() : [LastKey()];

    private int LastKey() => int.Parse(Argument("Add<Int32>("), CultureInfo.InvariantCulture);

    /// <summary>The last integers bound, in the order they were bound.</summary>
    private int[] LastKeys(int count) =>
        Binder
            .Calls.Where(call => call.StartsWith("Add<Int32>(", StringComparison.Ordinal))
            .TakeLast(count)
            .Select(call => int.Parse(call["Add<Int32>(".Length..^1], CultureInfo.InvariantCulture))
            .ToArray();

    private int[] LastArray() =>
        Argument("AddArray<Int32>(")
            .Split(',')
            .Select(key => int.Parse(key, CultureInfo.InvariantCulture))
            .ToArray();

    private string Argument(string prefix)
    {
        var call = Binder.Calls.Last(call => call.StartsWith(prefix, StringComparison.Ordinal));

        return call[prefix.Length..^1];
    }

    private static object Nullable(int? value) => value is { } present ? present : DBNull.Value;

    private readonly record struct FolioRow(string? Title, int Version, int? Binder);

    private readonly record struct LeafRow(int Folio, string Text);

    private readonly record struct NoticeRow(string Text, int Version);

    private readonly record struct TagRow(int Notice, string Label);

    private readonly record struct ParcelRow(int Crate, string Label);
}
