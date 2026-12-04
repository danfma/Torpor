using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Running;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.EndToEnd;
using Torpor.Benchmarks.Reporting;

namespace Torpor.Benchmarks;

public static class Program
{
    /// <summary>
    /// Prepares the database and verifies every library once, then hands the arguments to
    /// BenchmarkDotNet (for example <c>--filter *GetById* --launchCount 3</c>). Exits with
    /// <see cref="FailedBenchmarks.ExitCode"/> when a benchmark has no measurements (NA).
    /// </summary>
    public static async Task<int> Main(string[] args)
    {
        EndToEndBenchmarks.VerifyTargets(typeof(Program).Assembly);

        var connectionString = BenchmarkDatabase.ConnectionString;

        await BenchmarkDatabase.PrepareAsync(connectionString);
        await StoreVerification.RunAsync(connectionString);

        var summaries = BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(args, BenchmarkConfig.Create());

        var failed = FailedBenchmarks.In(summaries);

        if (!failed.Any)
        {
            return 0;
        }

        await Console.Error.WriteLineAsync("Torpor.Benchmarks: benchmarks without results (NA):");

        foreach (var description in failed.Descriptions)
        {
            await Console.Error.WriteLineAsync($"  {description}");
        }

        return FailedBenchmarks.ExitCode;
    }
}
