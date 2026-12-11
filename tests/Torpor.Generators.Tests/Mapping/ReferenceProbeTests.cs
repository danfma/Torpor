using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The compiler trusts a union's rules without checking them and method bodies are not in metadata,
/// so the generated <c>Verify()</c> probes the reference type at startup (ADR-0022, Decision 2): it
/// builds the three states through the constructors and checks what the generated code relies on.
/// </summary>
public sealed class ReferenceProbeTests
{
    private const string Domain = """
        using System;
        using Shop.Kernel;

        namespace Shop;

        public readonly record struct CustomerId
        {
            private CustomerId(Guid value) => Value = value;

            public Guid Value { get; }

            public static CustomerId From(Guid value) =>
                value == Guid.Empty ? throw new ArgumentException("A customer id cannot be empty.") : new(value);
        }

        public sealed class Customer : IIdentified<CustomerId>
        {
            private CustomerId _id;

            private Customer() { }

            public CustomerId Id => _id;
        }

        public sealed class Order
        {
            private Guid _id;
            private Reference<Customer, CustomerId> _customer;

            private Order() { }
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CustomerIdConverter : IValueConverter<CustomerId, Guid>
        {
            public static Guid ToProvider(CustomerId value) => value.Value;

            public static CustomerId FromProvider(Guid value) => CustomerId.From(value);
        }

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, Guid>();
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer, CustomerId>("_customer");
            }
        }
        """;

    private const string TextDomain = """
        using System;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Customer : IIdentified<string>
        {
            private string _id = "";

            private Customer() { }

            public string Id => _id;
        }

        public sealed class Order
        {
            private Guid _id;
            private Reference<Customer, string> _customer;

            private Order() { }
        }
        """;

    private const string TextMappings = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<string>("_id");
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer, string>("_customer");
            }
        }
        """;

    private const string Documented = ShopKernel.Documented + ShopKernel.UnionPolyfill;

    [Test]
    public async Task TheDocumentedSourcePassesTheProbe()
    {
        await Assert.That(Verify(Domain, Documented)).IsEqualTo("");
    }

    [Test]
    public async Task AValueObjectKeyThatRefusesTheEmptyGuidDoesNotBreakTheProbe()
    {
        // The probe builds a value-type key as default: no converter, no factory runs.
        await Assert.That(Verify(Domain, Documented)).DoesNotContain("could not build");
    }

    [Test]
    public async Task AKeyOnlyStateThatAnswersTrueForALoadedValueIsReportedNamingTheMember()
    {
        var malformed = Documented.Replace(
            "return _hasKey;",
            "return _hasKey || _target is not null;"
        );

        await Assert.That(malformed).IsNotEqualTo(Documented);

        await Assert
            .That(Verify(Domain, malformed))
            .Contains(
                "is not a well-formed reference: TryGetValue of the key-only state is true for a loaded reference"
            );
    }

    [Test]
    public async Task AHasValueThatIsAlwaysTrueIsReportedNamingTheMember()
    {
        var malformed = Documented.Replace(
            "public bool HasValue => _target is not null || _hasKey;",
            "public bool HasValue => true;"
        );

        await Assert.That(malformed).IsNotEqualTo(Documented);

        await Assert
            .That(Verify(Domain, malformed))
            .Contains("HasValue is true for the empty reference");
    }

    [Test]
    public async Task ALoadedStateThatDoesNotReadBackItsTargetIsReported()
    {
        var malformed = Documented.Replace(
            "value = new Loaded<T>(_target!);",
            "value = new Loaded<T>(default!);"
        );

        await Assert.That(malformed).IsNotEqualTo(Documented);

        await Assert
            .That(Verify(Domain, malformed))
            .Contains("the loaded state does not read back the target it was built with");
    }

    [Test]
    public async Task ATargetTheProbeCannotBuildIsReportedAsSuchNotAsAMalformedType()
    {
        var withoutConstructor = Domain.Replace(
            "private Customer() { }",
            "public Customer(int unused) { }"
        );

        var problems = Verify(withoutConstructor, Documented);

        await Assert.That(problems).Contains("could not build a probe value for Shop.Customer");
        await Assert.That(problems).DoesNotContain("is not a well-formed reference");
    }

    [Test]
    public async Task ATextKeyIsBuiltFromAFixedSampleBecauseTheTypeRefusesANullKey()
    {
        await Assert.That(Verify(TextDomain, Documented, TextMappings)).IsEqualTo("");
    }

    [Test]
    public async Task AKeyThatTheConverterRefusesTheSampleOfLeavesTheProbeUnavailableNotFailed()
    {
        // A class value object that validates its input: the probe's text sample is not a valid code.
        const string domain = """
            using System;
            using Shop.Kernel;

            namespace Shop;

            public sealed class Code : IEquatable<Code>
            {
                private Code(string value) => Value = value;

                public string Value { get; }

                public static Code From(string value) =>
                    value.StartsWith("C-", StringComparison.Ordinal)
                        ? new Code(value)
                        : throw new ArgumentException("A code starts with C-.");

                public bool Equals(Code? other) => other is not null && Value == other.Value;

                public override bool Equals(object? obj) => Equals(obj as Code);

                public override int GetHashCode() => Value.GetHashCode();
            }

            public sealed class Customer : IIdentified<Code>
            {
                private Code _id = null!;

                private Customer() { }

                public Code Id => _id;
            }

            public sealed class Order
            {
                private Guid _id;
                private Reference<Customer, Code> _customer;

                private Order() { }
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CodeConverter : IValueConverter<Code, string>
            {
                public static string ToProvider(Code value) => value.Value;

                public static Code FromProvider(string value) => Code.From(value);
            }

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Code>("_id").ConvertedBy<CodeConverter, string>();
                }
            }

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                    ManyToOne<Customer, Code>("_customer");
                }
            }
            """;

        await Assert.That(Verify(domain, Documented, mappings)).IsEqualTo("");
    }

    [Test]
    public async Task TheDocumentedConstructorRefusesAKeyOnlyStateWithANullKey()
    {
        var image = GeneratorHarness.CompileDomainAssembly(TextDomain, Documented);
        var assembly = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(
            new MemoryStream(image)
        );

        var states = assembly.GetType("Shop.Kernel.Unloaded`1")!.MakeGenericType(typeof(string));

        var reference = assembly
            .GetType("Shop.Kernel.Reference`2")!
            .MakeGenericType(assembly.GetType("Shop.Customer")!, typeof(string));

        var nullKey = Activator.CreateInstance(states, [null]);

        Exception? refused = null;

        try
        {
            Activator.CreateInstance(reference, nullKey);
        }
        catch (TargetInvocationException invocation)
        {
            refused = invocation.InnerException;
        }

        await Assert.That(refused).IsTypeOf<ArgumentException>();
    }

    private static string Verify(string domainSource, string kernel, string mappings = Mappings)
    {
        var reference = GeneratorHarness.CompileReferenceAssembly(domainSource, kernel);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(reference, mappings),
                out var generated,
                out var diagnostics
            );

        if (diagnostics.Length > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, diagnostics));
        }

        var persistence = GeneratorHarness.Emit(generated);

        return PersistenceVerification.Problems(
            GeneratorHarness.CompileDomainAssembly(domainSource, kernel),
            persistence
        );
    }
}
