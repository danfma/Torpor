using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Running;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.EndToEnd;
using Torpor.Benchmarks.Joins;
using Torpor.Benchmarks.Loading;
using Torpor.Benchmarks.Queries.ColumnMaps;
using Torpor.Benchmarks.Reporting;

namespace Torpor.Benchmarks;

public static class Program
{
    /// <summary>
    /// Prepares the database and verifies every library once, plus the stateless write or list
    /// or join write contenders when the run selects those benchmarks, then hands the arguments to
    /// BenchmarkDotNet (for example <c>--filter *GetById* --launchCount 3</c>). Exits with
    /// <see cref="RunOutcome.Failed"/> when a benchmark has no measurements or nothing ran.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        // The column map cache measurement runs one case per process and needs none of the set-up below.
        if (args is ["column-map-cache", .. var run])
        {
            return await MeasuredRun.MainAsync(run);
        }

        EndToEndBenchmarks.VerifyTargets(typeof(Program).Assembly);

        var connectionString = BenchmarkDatabase.ConnectionString;

        await BenchmarkDatabase.PrepareAsync(connectionString);
        await StoreVerification.RunAsync(connectionString);

        if (
            BenchmarkSelection.Includes(
                args,
                StatelessWriteBenchmarks.ClassesOf(typeof(Program).Assembly)
            )
        )
        {
            await StatelessWriteVerification.RunAsync(connectionString);
        }

        if (BenchmarkSelection.Includes(args, [typeof(StatelessListBenchmarks)]))
        {
            await StatelessListVerification.RunAsync(
                connectionString,
                StatelessListBenchmarks.RowCount
            );
        }

        await LoadingVerification.RunAsync(connectionString);

        if (BenchmarkSelection.Includes(args, JoinBenchmarks.ClassesOf(typeof(Program).Assembly)))
        {
            await JoinWriteVerification.RunAsync(connectionString);
            await JoinWriteProbes.RunAsync(connectionString);
        }

        var summaries = BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(args, BenchmarkConfig.Create());

        var outcome = RunOutcome.Of(args, summaries);

        await outcome.WriteToAsync(Console.Error);

        return outcome.ExitCode;
    }
}
