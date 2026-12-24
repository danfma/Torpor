using System;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// A join table of two composite keys, <c>(tenant_id, id)</c>, that share the tenant column, so the
/// table holds it once.
/// </summary>
internal sealed class TenantLayout : JoinLayout
{
    private const string Tenant = "11111111-1111-4111-8111-111111111111";

    private static readonly Guid TenantId = new(Tenant);

    private TenantLayout() { }

    public static TenantLayout Instance { get; } = new();

    public override string LinkTable => "join_bench_tenant_links";

    public override string Schema => """
        DROP TABLE IF EXISTS join_bench_tenant_links, join_bench_tenant_owners,
            join_bench_tenant_targets;
        CREATE TABLE join_bench_tenant_owners (
            tenant_id uuid NOT NULL, id bigint NOT NULL, PRIMARY KEY (tenant_id, id));
        CREATE TABLE join_bench_tenant_targets (
            tenant_id uuid NOT NULL, id bigint NOT NULL, PRIMARY KEY (tenant_id, id));
        CREATE TABLE join_bench_tenant_links (
            tenant_id uuid NOT NULL,
            owner_id bigint NOT NULL,
            target_id bigint NOT NULL,
            PRIMARY KEY (tenant_id, owner_id, target_id),
            FOREIGN KEY (tenant_id, owner_id) REFERENCES join_bench_tenant_owners (tenant_id, id),
            FOREIGN KEY (tenant_id, target_id) REFERENCES join_bench_tenant_targets (tenant_id, id)
        ) WITH (autovacuum_enabled = false);
        """;

    public override string Seed => $"""
        INSERT INTO join_bench_tenant_owners
        SELECT '{Tenant}', n FROM generate_series(0, {Owners - 1}) AS n;
        INSERT INTO join_bench_tenant_targets
        SELECT '{Tenant}', n FROM generate_series(0, {Targets - 1}) AS n;
        """;

    public override string Refill => $"""
        TRUNCATE join_bench_tenant_links;
        INSERT INTO join_bench_tenant_links (tenant_id, owner_id, target_id)
        SELECT '{Tenant}', o, t
        FROM generate_series({WrittenOwners}, {Owners - 1}) AS o
        CROSS JOIN generate_series(0, {FillerLinks - 1}) AS t;
        """;

    public override string Vacuum => "VACUUM ANALYZE join_bench_tenant_links";

    public override string InsertRow =>
        "INSERT INTO \"join_bench_tenant_links\" (\"tenant_id\", \"owner_id\", \"target_id\") VALUES ($1, $2, $3)";

    public override string DeleteRow =>
        "DELETE FROM \"join_bench_tenant_links\" WHERE \"tenant_id\" = $1 AND \"owner_id\" = $2 AND \"target_id\" = $3";

    public override string InsertUnnest =>
        "INSERT INTO \"join_bench_tenant_links\" (\"tenant_id\", \"owner_id\", \"target_id\") SELECT * FROM unnest($1, $2, $3)";

    public override string DeleteUnnest =>
        "DELETE FROM \"join_bench_tenant_links\" WHERE (\"tenant_id\", \"owner_id\", \"target_id\") IN (SELECT * FROM unnest($1, $2, $3))";

    public override string DeleteUnnestReturning =>
        "DELETE FROM \"join_bench_tenant_links\" AS j USING unnest($1, $2, $3) WITH ORDINALITY AS v(tenant_id, owner_id, target_id, ord) "
        + "WHERE j.\"tenant_id\" = v.tenant_id AND j.\"owner_id\" = v.owner_id AND j.\"target_id\" = v.target_id RETURNING v.ord";

    public override void BindRow(NpgsqlParameterCollection parameters, Link link)
    {
        parameters.Add(new NpgsqlParameter<Guid> { TypedValue = TenantId });
        parameters.Add(new NpgsqlParameter<long> { TypedValue = link.Owner });
        parameters.Add(new NpgsqlParameter<long> { TypedValue = link.Target });
    }

    public override void BindArrays(NpgsqlParameterCollection parameters, Link[] links)
    {
        var tenants = new Guid[links.Length];
        var owners = new long[links.Length];
        var targets = new long[links.Length];

        for (var index = 0; index < links.Length; index++)
        {
            tenants[index] = TenantId;
            owners[index] = links[index].Owner;
            targets[index] = links[index].Target;
        }

        parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = tenants });
        parameters.Add(new NpgsqlParameter<long[]> { TypedValue = owners });
        parameters.Add(new NpgsqlParameter<long[]> { TypedValue = targets });
    }

    public override string Fill(int firstOwner, int owners)
    {
        var added = $"generate_series({firstOwner}, {firstOwner + owners - 1})";

        return $"""
            INSERT INTO join_bench_tenant_owners SELECT '{Tenant}', {added};
            INSERT INTO join_bench_tenant_links (tenant_id, owner_id, target_id)
            SELECT '{Tenant}', o, t FROM {added} AS o
            CROSS JOIN generate_series(0, {FillerLinks - 1}) AS t;
            """;
    }
}
