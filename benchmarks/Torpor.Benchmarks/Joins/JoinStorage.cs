using System;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>Creates the tables of a layout and restores the join table between iterations.</summary>
internal sealed class JoinStorage : IDisposable
{
    private readonly JoinLayout _layout;

    public JoinStorage(string connectionString, JoinLayout layout)
    {
        var builder = new NpgsqlSlimDataSourceBuilder(connectionString);

        builder.EnableArrays();

        _layout = layout;
        DataSource = builder.Build();
    }

    public NpgsqlDataSource DataSource { get; }

    public void Create()
    {
        Execute(_layout.Schema);
        Execute(_layout.Seed);
    }

    /// <summary>
    /// Leaves the join table with the filler rows and, for each operation given, its links: the same
    /// rows in the same order for every contender, freshly vacuumed and analyzed.
    /// </summary>
    public void Restore(Link[][] stored)
    {
        Execute(_layout.Refill);
        Add(stored);
    }

    /// <summary>Adds the links of each operation to the join table, then vacuums and analyzes it.</summary>
    public void Add(Link[][] stored)
    {
        foreach (var links in stored)
        {
            using var command = DataSource.CreateCommand(_layout.InsertUnnest);

            _layout.BindArrays(command.Parameters, links);
            command.ExecuteNonQuery();
        }

        Execute(_layout.Vacuum);
    }

    public void Dispose() => DataSource.Dispose();

    public void Execute(string sql)
    {
        using var command = DataSource.CreateCommand(sql);

        // Loading a large join table takes longer than the default 30 seconds.
        command.CommandTimeout = 600;
        command.ExecuteNonQuery();
    }
}
