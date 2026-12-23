using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using Torpor.Mapping;
using Torpor.Sessions;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>Runs the startup verification of generated persistence code against a domain image.</summary>
internal static class PersistenceVerification
{
    /// <summary>
    /// Loads both assemblies in isolation and runs the registry's <c>VerifyAll()</c>, which reaches
    /// each persistence's <c>Verify()</c> through the contract (it is implemented explicitly). The
    /// problems of every mismatch, joined by a bar; empty when the mappings match.
    /// </summary>
    public static string Problems(byte[] domain, byte[] persistence)
    {
        var context = new IsolatedAssemblies(domain);

        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(persistence));

            var verifyAll = assembly
                .GetType("Shop.Persistence.TorporMappings")!
                .GetMethod("VerifyAll")!;

            try
            {
                verifyAll.Invoke(null, null);

                return "";
            }
            catch (TargetInvocationException invocation)
                when (invocation.InnerException is System.AggregateException failures)
            {
                var problems = failures
                    .InnerExceptions.OfType<MappingMismatchException>()
                    .SelectMany(mismatch => mismatch.Problems);

                return string.Join(" | ", problems);
            }
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>
    /// Loads both assemblies in isolation and registers the mappings in a new catalog, which reads
    /// each shape and so runs the static initialiser of each persistence.
    /// </summary>
    public static void Register(byte[] domain, byte[] persistence)
    {
        var context = new IsolatedAssemblies(domain);

        try
        {
            context
                .LoadFromStream(new MemoryStream(persistence))
                .GetType("Shop.Persistence.TorporMappings")!
                .GetMethod("AddTo")!
                .Invoke(null, [new MappingCatalog()]);
        }
        finally
        {
            context.Unload();
        }
    }

    /// <summary>
    /// Holds the domain image under its own name, and leaves everything else (Torpor and the
    /// framework) to the default context, so <see cref="MappingMismatchException"/> stays one type.
    /// </summary>
    private sealed class IsolatedAssemblies : AssemblyLoadContext
    {
        private readonly Assembly _domain;

        public IsolatedAssemblies(byte[] domain)
            : base(isCollectible: true)
        {
            _domain = LoadFromStream(new MemoryStream(domain));
        }

        protected override Assembly? Load(AssemblyName assemblyName) =>
            assemblyName.Name == _domain.GetName().Name ? _domain : null;
    }
}
