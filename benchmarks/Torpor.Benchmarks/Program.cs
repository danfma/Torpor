using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Running;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.EndToEnd;
using Torpor.Benchmarks.Loading;
using Torpor.Benchmarks.Reporting;

namespace Torpor.Benchmarks;

public static class Program
{
    /// <summary>
    /// Prepares the database and verifies every library once, then hands the arguments to
    /// BenchmarkDotNet (for example <c>--filter *GetById* --launchCount 3</c>). Exits with
    /// <see cref="RunOutcome.Failed"/> when a benchmark has no measurements or nothing ran.
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        EndToEndBenchmarks.VerifyTargets(typeof(Program).Assembly);

        var connectionString = BenchmarkDatabase.ConnectionString;

        await BenchmarkDatabase.PrepareAsync(connectionString);
        await StoreVerification.RunAsync(connectionString);

        if (
            BenchmarkSelection.Includes(
                args,
                typeof(StatelessInsertBenchmarks),
                typeof(StatelessUpdateBenchmarks)
            )
        )
        {
            await StatelessWriteVerification.RunAsync(connectionString);
        }

        await LoadingVerification.RunAsync(connectionString);

        var summaries = BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(args, BenchmarkConfig.Create());

        var outcome = RunOutcome.Of(args, summaries);

        await outcome.WriteToAsync(Console.Error);

        return outcome.ExitCode;
    }
}
