using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>What a ledger shows: a read model filled from native SQL, not a tracked entity.</summary>
/// <param name="Name">The ledger's name.</param>
public sealed record LedgerLabel(string Name);

/// <summary>
/// A context over the ledgers of this assembly, with <c>[Sql]</c> queries of every result the fake
/// database tests (ADR-0023, slice 2): an entity list and one entity, a scalar and a scalar list, a
/// class, a statement with no result.
/// </summary>
[Aggregate(typeof(Ledger))]
[Aggregate(typeof(TenantLedger))]
internal sealed partial class LedgerBook
{
    internal sealed partial class LedgerRepository
    {
        public partial ValueTask<IList<Ledger>> Paged(Page page);

        [Query("from l in Ledgers where l.Id == id select l")]
        public partial ValueTask<Ledger?> Matching(Guid id);

        [Query("from l in Ledgers where l.Id == id select l")]
        public partial ValueTask<Ledger> Single(Guid id);

        [Query("from l in Ledgers where l.Id == id select l.Id")]
        public partial ValueTask<Guid> IdOf(Guid id);

        [Query("from l in Ledgers where l.Id == id select l.Name")]
        public partial ValueTask<string> NameOf(Guid id);

        [Query("from l in Ledgers where l.Id == id select l.Id")]
        public partial ValueTask<IList<Guid>> IdsOf(Guid id);

        [Query("from l in Ledgers where l.Id != id orderby l.Id select l")]
        public partial ValueTask<long> CountOthers(Guid id);

        [Query("from l in Ledgers where ids.Contains(l.Id) select l")]
        public partial ValueTask<bool> AnyOf(IReadOnlyList<Guid> ids);

        [Sql("SELECT {l.*} FROM {Ledger l} WHERE {l.Id} = :id OR {l.Id} = :other")]
        public partial ValueTask<IList<Ledger>> Of(
            Guid id,
            Guid other,
            CancellationToken cancellationToken = default
        );

        [Sql("SELECT {l.*} FROM {Ledger l} WHERE {l.Id} = :id")]
        public partial ValueTask<Ledger?> Find(
            Guid id,
            CancellationToken cancellationToken = default
        );

        [Sql("SELECT {l.*} FROM {Ledger l} WHERE {l.Id} = :id")]
        public partial ValueTask<Ledger> Required(Guid id);

        [Sql("SELECT count(*) FROM {Ledger}")]
        public partial ValueTask<long> CountAll(CancellationToken cancellationToken = default);

        [Sql("SELECT max({Ledger.Id}) FROM {Ledger}")]
        public partial ValueTask<Guid?> Newest();

        [Sql("SELECT {Ledger.Id} FROM {Ledger}")]
        public partial ValueTask<IList<Guid?>> Ids();

        [Sql("SELECT {l.Id}::text AS name FROM {Ledger l} WHERE {l.Id} = :id")]
        public partial ValueTask<LedgerLabel?> LabelOf(Guid id);

        [Sql("SELECT {l.Id}::text AS name FROM {Ledger l}")]
        public partial ValueTask<IList<LedgerLabel>> Labels();

        [Sql("DELETE FROM {Ledger} WHERE {Ledger.Id} = :id")]
        public partial ValueTask Purge(Guid id, CancellationToken cancellationToken = default);
    }

    internal sealed partial class TenantLedgerRepository
    {
        [Query("from l in TenantLedgers where l.Id != id select l")]
        public partial ValueTask<IList<TenantLedger>> Others(Guid id);

        [Sql("SELECT {t.*} FROM {TenantLedger t}")]
        public partial ValueTask<IList<TenantLedger>> Every();

        [Sql("SELECT count(*) FROM {TenantLedger}")]
        public partial ValueTask<long> CountEvery();
    }
}
