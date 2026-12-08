using System;
using System.Linq;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using Torpor.Benchmarks.Contenders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// Opens, in each BenchmarkDotNet process, only the store of the library that process measures
/// (target-specific setup), so the Torpor and Dapper.AOT benchmarks also run as Native AOT. Every
/// end-to-end class names its benchmarks after the libraries, which the targets below rely on. The
/// host prepared the rows and verified the writes before any process started.
/// </summary>
public abstract class EndToEndBenchmarks
{
    // An auto-property, as before the per-target setup: the measured calls read it unchanged.
    protected OrderStores Stores { get; private set; } = null!;

    [GlobalSetup(Target = "Torpor")]
    public void OpenTorpor() => Open(stores => stores.OpenTorpor());

    [GlobalSetup(Target = "TorporFetch")]
    public void OpenTorporFetch() => Open(stores => stores.OpenTorpor());

    [GlobalSetup(Target = "TorporPerCommand")]
    public void OpenTorporPerCommand() => Open(stores => stores.OpenTorporPerCommand());

    [GlobalSetup(Target = "EfCore")]
    public void OpenEfCore() => Open(stores => stores.OpenEfCore());

    [GlobalSetup(Target = "EfCoreCompiled")]
    public void OpenEfCoreCompiled() => Open(stores => stores.OpenEfCoreCompiled());

    [GlobalSetup(Target = "Dapper")]
    public void OpenDapper() => Open(stores => stores.OpenDapper());

    [GlobalSetup(Target = "DapperAot")]
    public void OpenDapperAot() => Open(stores => stores.OpenDapperAot());

    [GlobalSetup(Target = "NHibernate")]
    public void OpenNHibernate() => Open(stores => stores.OpenNHibernate());

    [GlobalCleanup]
    public void CloseStores() => Stores?.Dispose();

    /// <summary>Opens one library's store, then the arguments; for setups of extra benchmarks.</summary>
    protected void Open(Action<OrderStores> open)
    {
        Stores = new OrderStores(BenchmarkDatabase.ConnectionString);
        open(Stores);
        PrepareArguments();
    }

    /// <summary>Computes what the benchmarks pass, outside the measurement; parameters are set by then.</summary>
    protected virtual void PrepareArguments() { }

    /// <summary>
    /// Fails at host start when an end-to-end benchmark has no setup that opens its store: it would
    /// otherwise fail only inside its own BenchmarkDotNet process, after the others had run.
    /// </summary>
    /// <exception cref="InvalidOperationException">A benchmark has no matching target.</exception>
    public static void VerifyTargets(Assembly assembly)
    {
        var classes = assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(EndToEndBenchmarks)));

        foreach (var benchmarkClass in classes)
        {
            var methods = benchmarkClass.GetMethods();

            var targets = methods
                .SelectMany(method => method.GetCustomAttributes<GlobalSetupAttribute>())
                .SelectMany(setup => setup.Targets ?? [])
                .ToHashSet();

            var missing = methods
                .Where(method => method.IsDefined(typeof(BenchmarkAttribute)))
                .Select(method => method.Name)
                .Where(name => !targets.Contains(name))
                .ToList();

            if (missing.Count > 0)
            {
                throw new InvalidOperationException(
                    $"{benchmarkClass.Name} has no [GlobalSetup(Target = ...)] for: {string.Join(", ", missing)}."
                );
            }
        }
    }
}
