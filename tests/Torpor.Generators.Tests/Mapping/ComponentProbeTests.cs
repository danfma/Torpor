using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The component probe of <c>Verify()</c> is the defence when the domain is recompiled without
/// recompiling the persistence assembly: the build checked the component against domain v1, and
/// at run time the persistence code meets domain v2, where the field was renamed.
/// </summary>
public sealed class ComponentProbeTests
{
    private const string DomainV1 = """
        using System;

        namespace Shop;

        public readonly struct Cash : IEquatable<Cash>
        {
            private readonly decimal _amount;

            public bool Equals(Cash other) => _amount == other._amount;
        }

        public sealed class Wallet
        {
            private readonly Guid _id;
            private Cash _cash;

            private Wallet() { }
        }
        """;

    private const string Mapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class WalletMapping : ClassMapping<Wallet>
        {
            public WalletMapping()
            {
                Table("wallets");
                Id<Guid>("_id");
                Component<Cash>("_cash", cash => cash.Field<decimal>("_amount"));
            }
        }
        """;

    private static readonly string DomainV2 = DomainV1.Replace(
        "_amount",
        "_value",
        StringComparison.Ordinal
    );

    [Test]
    public async Task VerifyReportsAComponentFieldMissingAtRunTime()
    {
        var domainV1 = GeneratorHarness.CompileReferenceAssembly(DomainV1);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domainV1, Mapping),
                out var generated,
                out var diagnostics
            );

        await Assert.That(diagnostics).IsEmpty();

        // The persistence code generated against v1, compiled against v2: private field names are
        // not checked by the compiler, so only Verify() can notice.
        var domainV2 = GeneratorHarness.CompileDomainAssembly(DomainV2);

        var persistence = GeneratorHarness.Emit(
            generated.ReplaceReference(domainV1, MetadataReference.CreateFromImage(domainV2))!
        );

        var problems = VerifyProblems(domainV2, persistence);

        await Assert.That(problems).IsEqualTo("Shop.Cash.field _amount (decimal) not found");
    }

    /// <summary>
    /// Loads both assemblies in isolation and runs the registry's <c>VerifyAll()</c>, which reaches
    /// <c>WalletPersistence.Verify()</c> through the contract (it is implemented explicitly).
    /// </summary>
    private static string VerifyProblems(byte[] domain, byte[] persistence)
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
                when (invocation.InnerException is AggregateException failures)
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
