using System;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>A join table of two single-column keys of one type.</summary>
internal sealed class KeyPairLayout<TKey> : JoinLayout
    where TKey : struct
{
    private readonly string _name;
    private readonly string _type;
    private readonly Func<string, string> _keyOf;
    private readonly TKey[] _owners;
    private readonly TKey[] _targets;

    private KeyPairLayout(
        string name,
        string type,
        Func<string, string> keyOf,
        Func<int, TKey> owner,
        Func<int, TKey> target
    )
    {
        _name = name;
        _type = type;
        _keyOf = keyOf;
        _owners = new TKey[Owners];
        _targets = new TKey[Targets];

        for (var number = 0; number < Owners; number++)
        {
            _owners[number] = owner(number);
        }

        for (var number = 0; number < Targets; number++)
        {
            _targets[number] = target(number);
        }
    }

    public static KeyPairLayout<long> Longs { get; } =
        new(
            "long",
            "bigint",
            static number => number,
            static number => number,
            static number => number
        );

    public static KeyPairLayout<Guid> Guids { get; } =
        new(
            "guid",
            "uuid",
            static number => $"('00000000-0000-4000-8000-' || lpad({number}::text, 12, '0'))::uuid",
            GuidOf,
            GuidOf
        );

    private string OwnerTable => $"join_bench_{_name}_owners";

    private string TargetTable => $"join_bench_{_name}_targets";

    public override string LinkTable => $"join_bench_{_name}_links";

    public override string Schema => $"""
        DROP TABLE IF EXISTS {LinkTable}, {OwnerTable}, {TargetTable};
        CREATE TABLE {OwnerTable} (id {_type} PRIMARY KEY);
        CREATE TABLE {TargetTable} (id {_type} PRIMARY KEY);
        CREATE TABLE {LinkTable} (
            owner_id {_type} NOT NULL REFERENCES {OwnerTable} (id),
            target_id {_type} NOT NULL REFERENCES {TargetTable} (id),
            PRIMARY KEY (owner_id, target_id)
        ) WITH (autovacuum_enabled = false);
        """;

    public override string Seed => $"""
        INSERT INTO {OwnerTable} SELECT {_keyOf("n")} FROM generate_series(0, {Owners - 1}) AS n;
        INSERT INTO {TargetTable} SELECT {_keyOf("n")} FROM generate_series(0, {Targets - 1}) AS n;
        """;

    public override string Refill => $"""
        TRUNCATE {LinkTable};
        INSERT INTO {LinkTable} (owner_id, target_id)
        SELECT o.id, t.id
        FROM (SELECT {_keyOf("n")} AS id
              FROM generate_series({WrittenOwners}, {Owners - 1}) AS n) AS o
        CROSS JOIN (SELECT {_keyOf("n")} AS id
              FROM generate_series(0, {FillerLinks - 1}) AS n) AS t;
        """;

    public override string Vacuum => $"VACUUM ANALYZE {LinkTable}";

    public override string InsertRow =>
        $"INSERT INTO \"{LinkTable}\" (\"owner_id\", \"target_id\") VALUES ($1, $2)";

    public override string DeleteRow =>
        $"DELETE FROM \"{LinkTable}\" WHERE \"owner_id\" = $1 AND \"target_id\" = $2";

    public override string InsertUnnest =>
        $"INSERT INTO \"{LinkTable}\" (\"owner_id\", \"target_id\") SELECT * FROM unnest($1, $2)";

    public override string DeleteUnnest =>
        $"DELETE FROM \"{LinkTable}\" WHERE (\"owner_id\", \"target_id\") IN (SELECT * FROM unnest($1, $2))";

    public override string DeleteUnnestReturning =>
        $"DELETE FROM \"{LinkTable}\" AS j USING unnest($1, $2) WITH ORDINALITY AS v(owner_id, target_id, ord) "
        + "WHERE j.\"owner_id\" = v.owner_id AND j.\"target_id\" = v.target_id RETURNING v.ord";

    public override void BindRow(NpgsqlParameterCollection parameters, Link link)
    {
        parameters.Add(new NpgsqlParameter<TKey> { TypedValue = _owners[link.Owner] });
        parameters.Add(new NpgsqlParameter<TKey> { TypedValue = _targets[link.Target] });
    }

    public override void BindArrays(NpgsqlParameterCollection parameters, Link[] links)
    {
        var owners = new TKey[links.Length];
        var targets = new TKey[links.Length];

        for (var index = 0; index < links.Length; index++)
        {
            owners[index] = _owners[links[index].Owner];
            targets[index] = _targets[links[index].Target];
        }

        parameters.Add(new NpgsqlParameter<TKey[]> { TypedValue = owners });
        parameters.Add(new NpgsqlParameter<TKey[]> { TypedValue = targets });
    }

    public override string Fill(int firstOwner, int owners)
    {
        var added = $"generate_series({firstOwner}, {firstOwner + owners - 1})";

        return $"""
            INSERT INTO {OwnerTable} SELECT {_keyOf(added)};
            INSERT INTO {LinkTable} (owner_id, target_id)
            SELECT {_keyOf("o")}, {_keyOf("t")} FROM {added} AS o
            CROSS JOIN generate_series(0, {FillerLinks - 1}) AS t;
            """;
    }

    // The same value the SQL of the seed builds from the number.
    private static Guid GuidOf(int number) => new($"00000000-0000-4000-8000-{number:D12}");
}
