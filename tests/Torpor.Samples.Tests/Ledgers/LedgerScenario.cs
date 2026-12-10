using System;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>A session over the fake database with the ledger domain registered, and the SQL its tests expect (ADR-0019).</summary>
internal static class LedgerScenario
{
    public const string InsertLedger = "INSERT INTO \"ledgers\" (\"id\", \"name\") VALUES ($1, $2)";

    public const string InsertPosting =
        "INSERT INTO \"postings\" (\"id\", \"memo\", \"ledger_id\") VALUES ($1, $2, $3)";

    public const string UpdatePosting = "UPDATE \"postings\" SET \"memo\" = $1 WHERE \"id\" = $2";

    public const string DeletePosting = "DELETE FROM \"postings\" WHERE \"id\" = $1";

    public const string DeleteLedger = "DELETE FROM \"ledgers\" WHERE \"id\" = $1";

    public const string SelectPostingsOfLedger =
        "SELECT \"id\", \"memo\" FROM \"postings\" WHERE \"ledger_id\" = $1";

    public const string SelectPostingsOfLedgers =
        "SELECT \"id\", \"memo\", \"ledger_id\" FROM \"postings\" WHERE \"ledger_id\" = ANY($1)";

    public static readonly Guid LedgerId = Guid.Parse("a0000000-0000-0000-0000-000000000001");

    public static readonly Guid OtherLedgerId = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    public static SessionScenario Open() => new(register: Register);

    /// <summary>A scenario with the tenant-scoped ledger and posting only: a factory with a tenant-scoped type requires every session to name its tenant.</summary>
    public static SessionScenario OpenTenant() => new(register: RegisterTenant);

    public static Guid Id(int number) => new($"b0000000-0000-0000-0000-{number:D12}");

    public static (string Name, object? Value)[] LedgerRow(Guid id, string name) =>
        [("id", id), ("name", name)];

    public static (string Name, object? Value)[] PostingRow(Guid id, string memo) =>
        [("id", id), ("memo", memo)];

    public static (string Name, object? Value)[] KeyedPostingRow(
        Guid id,
        string memo,
        Guid ledgerId
    ) => [("id", id), ("memo", memo), ("ledger_id", ledgerId)];

    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<LedgerPersistence, Ledger, Guid, LedgerSnapshot>();
        catalog.Add<PostingPersistence, Posting, Guid, PostingSnapshot>();
    }

    private static void RegisterTenant(MappingCatalog catalog)
    {
        catalog.Add<TenantLedgerPersistence, TenantLedger, Guid, TenantLedgerSnapshot>();
        catalog.Add<TenantPostingPersistence, TenantPosting, Guid, TenantPostingSnapshot>();
    }
}
