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
    /// BenchmarkDotNet (for example <c>--filter *GetById* --launchCount 3</c>).
    /// </summary>
    public static async Task Main(string[] args)
    {
        EndToEndBenchmarks.VerifyTargets(typeof(Program).Assembly);

        var connectionString = BenchmarkDatabase.ConnectionString;

        await BenchmarkDatabase.PrepareAsync(connectionString);
        await StoreVerification.RunAsync(connectionString);

        BenchmarkSwitcher
            .FromAssembly(typeof(Program).Assembly)
            .Run(args, BenchmarkConfig.Create());
    }
}
