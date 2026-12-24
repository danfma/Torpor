using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Diagnostics;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Random sequences over the element lists of a few owners, against a table kept from the
/// statements the session sends (ADR-0036, Decision 2): whatever list is assigned, given back,
/// read or edited, an accepted flush leaves the rows the owner's field holds. The seeds are fixed,
/// and a failure names its seed and lists its operations.
/// </summary>
public sealed class ElementListRandomTests
{
    private const int Owners = 3;
    private const int Steps = 40;
    private const int Seeds = 40_000;
    private const int Parts = 4;

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task AnAcceptedFlushLeavesTheRowsTheFieldHolds(int part)
    {
        var table = new Table();
        var factory = table.CreateFactory();
        var failure = default(string);

        for (var seed = part; seed < Seeds && failure is null; seed += Parts)
        {
            failure = await new Run(seed, table, factory).FailureAsync();
        }

        await Assert.That(failure).IsNull();
    }

    private enum Standing
    {
        Untracked,
        Added,
        Loaded,
        Deleted,
        DeletedUnseen,
    }

    private sealed class Holder(Owner entity, Standing standing)
    {
        public Owner Entity { get; } = entity;

        public Standing Standing { get; set; } = standing;

        public bool ReadOnly { get; set; }

        /// <summary>Every list the field held, to be given back.</summary>
        public List<IList<string>> Lists { get; } = [];

        public void KeepList()
        {
            if (!Lists.Any(list => ReferenceEquals(list, Entity.Tags)))
            {
                Lists.Add(Entity.Tags);
            }
        }

        public void Untrack()
        {
            Standing = Standing.Untracked;
            ReadOnly = false;
        }
    }

    private sealed class Run(int seed, Table table, SessionFactory factory)
    {
        private readonly Random _random = new(seed);
        private readonly List<string> _log = [];
        private readonly Holder[] _holders = new Holder[Owners];
        private ISession _session = null!;
        private bool _left;
        private int _values;

        public async Task<string?> FailureAsync()
        {
            table.Rows.Clear();
            _session = factory.OpenSession();

            try
            {
                for (var id = 0; id < Owners; id++)
                {
                    if (Chance(2, 3))
                    {
                        table.Of(id).Add(Value());
                    }

                    _holders[id] = Chance(3, 4) ? Added(id) : await LoadedAsync(id);
                    _log.Add(
                        $"start {id} {_holders[id].Standing} rows={Text(table.Of(id))} field={Field(_holders[id])}"
                    );
                }

                for (var step = 0; step < Steps; step++)
                {
                    await StepAsync();
                }

                return null;
            }
            catch (InvalidOperationException discarded)
                when (discarded.Message.StartsWith(
                        "The session must be discarded",
                        StringComparison.Ordinal
                    )
                )
            {
                return null;
            }
            catch (Exception failure)
            {
                return $"seed {seed}: {failure.Message}\n  {string.Join("\n  ", _log)}";
            }
            finally
            {
                _session.Dispose();
            }
        }

        private async Task StepAsync()
        {
            // One owner takes most steps, so that long chains of operations on it come up.
            var id = Chance(1, 2) ? 0 : _random.Next(Owners);
            var holder = _holders[id];

            holder.KeepList();

            // The weights, out of 114. Evictions, deletions and new sessions are rare: they put an
            // owner on record for good, and the sequences before that are the delicate ones.
            switch (_random.Next(114))
            {
                case < 12:
                    Assign(id, holder);

                    break;
                case >= 12 and < 30:
                    GiveBack(id, holder);

                    break;
                case >= 30 and < 45:
                    Edit(id, holder.Entity.Tags);

                    break;
                case >= 45 and < 48:
                    Edit(id, holder.Lists[_random.Next(holder.Lists.Count)]);

                    break;
                case >= 48 and < 57:
                    await ReadAsync(id, holder, _random.Next(holder.Lists.Count));

                    break;
                case >= 57 and < 75:
                    ToggleReadOnly(id, holder);

                    break;
                case >= 75 and < 99:
                    await FlushAsync();

                    break;
                case 99:
                    Evict(id, holder);

                    break;
                case 100:
                    Delete(id, holder);

                    break;
                case >= 101 and < 107:
                    AddBack(id, holder);

                    break;
                case >= 107 and < 110:
                    await GetNewInstanceAsync(id, holder);

                    break;
                case >= 110 and < 113:
                    PassReadOnly(id, holder);

                    break;
                default:
                    ClearOrChangeSession();

                    break;
            }
        }

        private void Assign(int id, Holder holder)
        {
            holder.Entity.Tags = Chance(1, 4) ? [] : [Value()];
            _log.Add($"assign {id} a new list {Field(holder)}");
        }

        private void ToggleReadOnly(int id, Holder holder)
        {
            if (holder.Standing != Standing.Loaded)
            {
                return;
            }

            holder.ReadOnly = !holder.ReadOnly;
            _session.SetReadOnly(holder.Entity, holder.ReadOnly);
            _log.Add($"read-only {id} {holder.ReadOnly}");
        }

        private async Task GetNewInstanceAsync(int id, Holder holder)
        {
            if (holder.Standing != Standing.Untracked || !Chance(1, 2))
            {
                return;
            }

            _holders[id] = await LoadedAsync(id);
            _log.Add($"get a new instance of {id}");
        }

        private void GiveBack(int id, Holder holder)
        {
            // Mostly a recent one: a long sequence on the same few lists finds more.
            var recent = Chance(3, 4) ? Math.Min(3, holder.Lists.Count) : holder.Lists.Count;
            var given = holder.Lists.Count - 1 - _random.Next(recent);

            holder.Entity.Tags = holder.Lists[given];
            _log.Add($"give {id} back list #{given} {Field(holder)}");
        }

        // Read-only and writable again in one step, so that a promotion often finds a list given
        // back meanwhile.
        private void PassReadOnly(int id, Holder holder)
        {
            if (holder.Standing != Standing.Loaded)
            {
                return;
            }

            _session.SetReadOnly(holder.Entity, true);
            _log.Add($"read-only {id} True");

            if (Chance(2, 3))
            {
                GiveBack(id, holder);
            }

            _session.SetReadOnly(holder.Entity, false);
            holder.ReadOnly = false;
            _log.Add($"read-only {id} False");
        }

        private void Edit(int id, IList<string> list)
        {
            if (list.IsReadOnly)
            {
                return;
            }

            try
            {
                if (Chance(1, 4))
                {
                    list.Clear();
                }
                else
                {
                    list.Add(Value());
                }

                _log.Add($"edit a list of {id}, now [{Text(list)}]");
            }
            catch (LazyInitializationException)
            {
                _log.Add($"edit a list of {id} throws");
            }
        }

        private async Task ReadAsync(int id, Holder holder, int which)
        {
            var list = holder.Lists[which];
            var unread = !IsRead(list);
            var dirty = unread && _session.IsDirty();

            try
            {
                if (unread && Chance(1, 2))
                {
                    try
                    {
                        await _session.InitializeAsync(list);
                    }
                    catch (ArgumentException)
                    {
                        // A list of another session, or of an owner that left this one.
                    }
                }

                _ = list.Count;
                _log.Add($"read list #{which} of {id} [{Text(list)}] unread={unread}");

                if (!unread)
                {
                    return;
                }

                Check(Text(list) == Text(table.Of(id)), "a read differs from the rows");
                Check(dirty || !_session.IsDirty(), "a read made the session dirty");
                Check(
                    holder.Standing != Standing.Untracked || _left,
                    "an unread list of an untracked owner was read"
                );
            }
            catch (LazyInitializationException)
            {
                _log.Add($"read list #{which} of {id} throws");
                Check(unread, "a read list threw");
            }
        }

        private async Task FlushAsync()
        {
            var before = table.Rows.ToDictionary(rows => rows.Key, rows => rows.Value.ToList());
            var wanted = _holders.Select((holder, id) => Wanted(id, holder)).ToArray();

            // Asking first brings every list up to date, so it is left out half the time.
            var dirty = Chance(1, 2) ? (bool?)_session.IsDirty() : null;
            var rejects = Chance(1, 5);

            table.FailsAfter = rejects ? _random.Next(4) : -1;
            table.Writes = 0;

            try
            {
                if (Chance(1, 2))
                {
                    _session.Flush();
                }
                else
                {
                    await _session.FlushAsync();
                }
            }
            catch (InvalidOperationException failure)
                when (failure.Message.Contains("read-only", StringComparison.Ordinal)
                    || failure.Message.Contains("rejected by the script", StringComparison.Ordinal)
                )
            {
                table.Restore(before);
                _log.Add($"flush fails: {failure.Message}");
                Check(rejects || _holders.Any(holder => holder.ReadOnly), "an unexpected refusal");
                Check(dirty != false, "clean by IsDirty, yet the flush failed");

                return;
            }
            finally
            {
                table.FailsAfter = -1;
            }

            _log.Add(
                $"flush dirty={dirty} writes={table.Writes} rows={string.Join(" ", Enumerable.Range(0, Owners).Select(id => $"{id}=[{Text(table.Of(id))}]"))}"
            );

            for (var id = 0; id < Owners; id++)
            {
                Check(
                    Text(table.Of(id)) == wanted[id],
                    $"owner {id}: rows [{Text(table.Of(id))}], expected [{wanted[id]}]"
                );
            }

            Check(dirty != false || table.Writes == 0, "clean by IsDirty, yet the flush wrote");

            foreach (var holder in _holders)
            {
                if (holder.Standing is Standing.Deleted or Standing.DeletedUnseen)
                {
                    holder.Untrack();
                }
                else if (holder.Standing == Standing.Added)
                {
                    holder.Standing = Standing.Loaded;
                }
            }

            Check(!_session.IsDirty(), "dirty after an accepted flush");
        }

        // The rows an accepted flush leaves: what the field holds, or what is stored when the field
        // is unread or the session does not track the owner.
        private string Wanted(int id, Holder holder) =>
            holder.Standing switch
            {
                Standing.Untracked => Text(table.Of(id)),
                Standing.Deleted or Standing.DeletedUnseen => "",
                Standing.Added => IsRead(holder.Entity.Tags) ? Text(holder.Entity.Tags) : "",
                _ => IsRead(holder.Entity.Tags) ? Text(holder.Entity.Tags) : Text(table.Of(id)),
            };

        private void Evict(int id, Holder holder)
        {
            if (holder.Standing != Standing.Untracked)
            {
                _session.Evict(holder.Entity);
                holder.Untrack();
                _log.Add($"evict {id}");
            }
        }

        private void Delete(int id, Holder holder)
        {
            if (holder.Standing is Standing.Deleted or Standing.DeletedUnseen)
            {
                return;
            }

            _session.Delete(holder.Entity);
            holder.Standing = holder.Standing switch
            {
                Standing.Untracked => Standing.DeletedUnseen,
                Standing.Added => Standing.Untracked,
                _ => Standing.Deleted,
            };
            _log.Add($"delete {id}, now {holder.Standing}");
        }

        private void AddBack(int id, Holder holder)
        {
            if (holder.Standing == Standing.Deleted)
            {
                _session.Add(holder.Entity);
                holder.Standing = Standing.Loaded;
                _log.Add($"take back the delete of {id}");
            }
            else if (holder.Standing == Standing.Untracked)
            {
                table.Of(id).Clear();
                _session.Add(holder.Entity);
                holder.Standing = Standing.Added;
                _log.Add($"add {id} again with {Field(holder)}");
            }
        }

        private void ClearOrChangeSession()
        {
            if (Chance(1, 2))
            {
                _session.Clear();

                foreach (var holder in _holders)
                {
                    holder.Untrack();
                }

                _log.Add("clear");

                return;
            }

            var how = _random.Next(3);

            if (how == 0)
            {
                _session.Clear();
            }
            else if (how == 1)
            {
                _session.Dispose();
            }

            // A session left open still loads for the lists it handed out.
            _left |= how == 2;
            _session = factory.OpenSession();
            _log.Add(
                $"a new session, the old one {(how == 0 ? "cleared" : how == 1 ? "disposed" : "left open")}"
            );

            foreach (var holder in _holders)
            {
                holder.KeepList();
                table.Of(holder.Entity.Id).Clear();
                _session.Add(holder.Entity);
                holder.Standing = Standing.Added;
                holder.ReadOnly = false;
            }
        }

        private Holder Added(int id)
        {
            table.Of(id).Clear();

            var owner = new Owner(id) { Tags = Chance(1, 3) ? [] : [Value()] };

            _session.Add(owner);

            return new Holder(owner, Standing.Added);
        }

        private async Task<Holder> LoadedAsync(int id)
        {
            var owner = Chance(1, 2)
                ? _session.Get<Owner, int>(id)
                : await _session.GetAsync<Owner, int>(id);

            return new Holder(owner!, Standing.Loaded);
        }

        private static void Check(bool holds, string otherwise)
        {
            if (!holds)
            {
                throw new InvalidOperationException($"CHECK: {otherwise}");
            }
        }

        private bool Chance(int of, int times) => _random.Next(times) < of;

        private string Value() => $"v{_values++}";

        private static bool IsRead(IList<string> list) =>
            list is not IPersistentCollection persistent || persistent.IsInitialized;

        private static string Text(IEnumerable<string> list) => string.Join(",", list);

        private static string Field(Holder holder) =>
            IsRead(holder.Entity.Tags) ? $"[{Text(holder.Entity.Tags)}]" : "(unread)";
    }

    /// <summary>The element rows of every owner, kept from the statements the sessions send.</summary>
    private sealed class Table
    {
        public Dictionary<int, List<string>> Rows { get; private set; } = [];

        public int Writes { get; set; }

        /// <summary>The number of writes that succeed before one is rejected; -1 for all.</summary>
        public int FailsAfter { get; set; } = -1;

        public List<string> Of(int id) => Rows.TryGetValue(id, out var rows) ? rows : Rows[id] = [];

        public void Restore(Dictionary<int, List<string>> rows) => Rows = rows;

        public SessionFactory CreateFactory()
        {
            var driver = new ScriptedDriver
            {
                RecordsEvents = false,
                CreateParameters = static () => new ListParameters(),
                AffectedFor = Apply,
                ReaderFor = Read,
            };
            var provider = new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new ValueBinder(PlaceholderStyle.Positional),
                new ScriptedDataSource(driver)
            );

            return SessionFactory.Create(provider, static catalog =>
                catalog.Add<OwnerPersistence, Owner, int, OwnerSnapshot>()
            );
        }

        private int Apply(DbCommand command)
        {
            if (FailsAfter == 0)
            {
                throw new InvalidOperationException("A write rejected by the script.");
            }

            FailsAfter = FailsAfter > 0 ? FailsAfter - 1 : FailsAfter;
            Writes++;

            var sql = command.CommandText;

            if (sql.Contains("random_owner_tags", StringComparison.Ordinal))
            {
                var rows = Of((int)command.Parameters[0].Value!);

                if (sql.StartsWith("DELETE", StringComparison.Ordinal))
                {
                    rows.Clear();
                }
                else
                {
                    rows.Add((string)command.Parameters[command.Parameters.Count - 1].Value!);
                }
            }

            return 1;
        }

        private DataTableReader Read(DbCommand command)
        {
            var table = new DataTable();
            var key = command.Parameters[0].Value!;

            if (command.CommandText.Contains("random_owner_tags", StringComparison.Ordinal))
            {
                table.Columns.Add("owner_id", typeof(int));
                table.Columns.Add("tag", typeof(string));

                // A batched load binds the keys of several owners.
                foreach (var id in key as int[] ?? [(int)key])
                {
                    foreach (var row in Of(id))
                    {
                        table.Rows.Add(id, row);
                    }
                }
            }
            else
            {
                table.Columns.Add("id", typeof(int));
                table.Columns.Add("name", typeof(string));
                table.Rows.Add((int)key, "owner");
            }

            return table.CreateDataReader();
        }
    }

    private sealed class Owner(int id)
    {
        public IList<string> Tags = [];

        public int Id { get; } = id;
    }

    private readonly record struct OwnerSnapshot;

    private sealed class OwnerPersistence : IEntityPersistence<Owner, int, OwnerSnapshot>
    {
        private static readonly EntityShape CachedShape = EntityShape.Create(
            TableName.From("random_owners"),
            ["id", "name"],
            ["id"]
        );

        private static readonly EntityAssociations CachedAssociations = EntityAssociations.Create(
            [],
            [],
            [
                new ElementCollectionEdge<Owner, string>(
                    TableName.From("random_owner_tags"),
                    KeyColumns.Of("owner_id"),
                    [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                    nameof(Owner.Tags),
                    BatchSize.From(2),
                    static owner => owner.Tags,
                    static (reader, ordinals) => reader.GetString(ordinals[0]),
                    static (value, sink) => sink.Add(value)
                ),
            ]
        );

        public static EntityShape Shape => CachedShape;

        public static EntityAssociations Associations => CachedAssociations;

        public static void EnsureTenant(
            Owner entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static void FillTenant(Owner entity, Guid tenant) { }

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => reader.GetInt32(columns[0]);

        public static Owner Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new(id);

        public static void Refresh<TColumns>(Owner entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Owner entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static OwnerSnapshot Capture(Owner entity) => default;

        public static int IdOf(Owner entity) => entity.Id;

        public static ColumnSet Changes(Owner entity, in OwnerSnapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) => sink.Add(id);

        public static void BindInsert(Owner entity, ParameterSink sink)
        {
            sink.Add(entity.Id);
            sink.Add("owner");
        }

        public static void BindUpdate(
            Owner entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) => sink.Add(entity.Id);

        public static void BindVersion(Owner entity, ParameterSink sink) { }

        public static bool MatchesRowVersion<TColumns>(
            Owner entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Owner entity) { }

        public static void AcceptGeneratedVersion(Owner entity, uint version) { }

        public static void AcceptInsertedVersion(Owner entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static void AttachLoaders(
            Owner entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) =>
            CollectionAttachment.AttachElement(
                ref entity.Tags,
                entity,
                loaders.ElementCollection<string>(0),
                origin
            );

        public static void CascadeCollections(Owner entity, CollectionCascade cascade) =>
            cascade.VisitElement(0, ref entity.Tags, entity.Id);

        public static void Verify() { }
    }
}
