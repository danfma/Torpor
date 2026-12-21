using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The reference type a domain declares (ADR-0022, Decision 2): recognized by shape from
/// <c>[assembly: ReferenceType(typeof(Reference&lt;,&gt;))]</c>, so the domain references nothing of
/// Torpor. TORP0068 to TORP0071 and what a refused declaration still generates.
/// </summary>
public sealed class ReferenceTypeShapeTests
{
    private const string States = """
        public readonly record struct Loaded<T>(T Target)
            where T : class;

        public readonly record struct Unloaded<TId>(TId Key)
            where TId : notnull;
        """;

    /// <summary>A reference type that has the shape; every near miss below breaks one rule of it.</summary>
    private const string Valid = """
        public readonly struct Reference<T, TId>
            where T : class
            where TId : notnull, IEquatable<TId>
        {
            public Reference(Loaded<T>? loaded) { }

            public Reference(Unloaded<TId>? unloaded) { }

            public bool HasValue => false;

            public bool TryGetValue(out Loaded<T> value)
            {
                value = default;

                return false;
            }

            public bool TryGetValue(out Unloaded<TId> value)
            {
                value = default;

                return false;
            }
        }
        """;

    private const string Domain = """
        using System;

        namespace Shop;

        public sealed class Customer
        {
            private Guid _id;
        }

        public sealed class Order
        {
            private Guid _id;
        }
        """;

    private const string KeyedDomain = """
        using System;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Customer : IIdentified<Guid>
        {
            private Guid _id;

            public Guid Id => _id;
        }

        public sealed class Order
        {
            private Guid _id;
        }

        public sealed class Region
        {
            private string _id = "";
        }

        public sealed class Place
        {
            private Guid _id;
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<Guid>("_id");
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer, Guid>("_customer");
            }
        }
        """;

    [Test]
    public async Task TheDocumentedSourceWithItsPolyfillIsRecognizedAndGeneratesCleanCode()
    {
        var (run, output) = Run(KeyedDomain, ShopKernel.Documented, ShopKernel.UnionPolyfill);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Errors(output)).IsEmpty();
        await Assert
            .That(PersistenceOf(run, "OrderMapping"))
            .Contains("TryGetValue(out global::Shop.Kernel.Loaded<global::Shop.Customer> loaded)");
    }

    [Test]
    public async Task ATypeWithoutTheUnionAttributeIsRecognizedAsWell()
    {
        var (run, output) = Run(Domain, ShopKernel.Kernel(States + Valid));

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Errors(output)).IsEmpty();
    }

    [Test]
    public async Task ARecognizedTypeIsFoundThroughAProjectReference()
    {
        var domain = GeneratorHarness.DomainCompilation(Domain, ShopKernel.Kernel(States + Valid));

        var run = Generate(domain.ToMetadataReference());

        await Assert.That(Ids(run.Run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task ARecognizedTypeIsFoundThroughAMetadataOnlyReference()
    {
        var run = Generate(
            GeneratorHarness.CompileReferenceAssembly(Domain, ShopKernel.Kernel(States + Valid))
        );

        await Assert.That(Ids(run.Run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task ATypeInItsOwnKernelAssemblyIsFoundThroughTheDomainThatUsesIt()
    {
        var kernel = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(
                GeneratorHarness.DomainCompilation(
                    "namespace Kernel { }",
                    ShopKernel.Kernel(States + Valid),
                    assemblyName: "Shop.Kernel"
                ),
                new EmitOptions(metadataOnly: true, includePrivateMembers: false)
            )
        );

        // The domain references the kernel assembly; the infrastructure references both.
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain, kernel: null, kernel);

        var run = Generate(domain, declaration: ShopKernel.Declaration, kernel);

        await Assert.That(Ids(run.Run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task ANet10DomainWithTheInternalPolyfillAndInternalsVisibleToCompilesUnderWarningsAsErrors()
    {
        // The polyfill is internal in the domain and visible to the infrastructure: generated code
        // names no union type, so nothing in the infrastructure can clash with it (CS0436).
        const string visible =
            "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop.Persistence\")]\nnamespace Shop;";

        var domain = GeneratorHarness.CompileReferenceAssembly(
            KeyedDomain.Replace("namespace Shop;", visible),
            ShopKernel.Documented + ShopKernel.UnionPolyfill
        );

        var run = Generate(domain, options: options =>
            options.WithGeneralDiagnosticOption(ReportDiagnostic.Error)
        );

        await Assert.That(Ids(run.Run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task ADomainWithoutTheAttributeIsTorp0068OnEachReferenceCall()
    {
        var run = Generate(GeneratorHarness.CompileReferenceAssembly(Domain), declaration: null);

        await Assert.That(Ids(run.Run)).IsEquivalentTo(["TORP0068"], CollectionOrdering.Matching);
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task ADomainWithoutReferencesNeedsNoAttribute()
    {
        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationDeclaring(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            declaration: null,
            mappings
        );

        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    [Arguments(
        "public readonly struct Reference<T, TId>",
        "public sealed class Reference<T, TId>",
        "rule 1: 'Shop.Kernel.Reference<T, TId>' is a class, not a struct"
    )]
    [Arguments(
        "public Reference(Loaded<T>? loaded) { }",
        "public Reference(T target) { }",
        "takes the raw type parameter 'T'"
    )]
    [Arguments(
        "public Reference(Unloaded<TId>? unloaded) { }",
        "public Reference(TId key) { }",
        "takes the raw type parameter 'TId'"
    )]
    [Arguments(
        "public bool HasValue => false;",
        "public Reference(string text) { }",
        "has 3 public one-parameter constructors"
    )]
    [Arguments(
        "public Reference(Unloaded<TId>? unloaded) { }",
        "private Reference(Unloaded<TId>? unloaded) { }",
        "has 1 public one-parameter constructors; it needs two"
    )]
    [Arguments(
        "public Reference(Unloaded<TId>? unloaded) { }",
        "public Reference(Loaded<T>? other, int ignored) { }",
        "has 1 public one-parameter constructors"
    )]
    [Arguments(
        "public Reference(Unloaded<TId>? unloaded) { }",
        "public Reference(Loaded<T> other) { }",
        "both constructors of 'Shop.Kernel.Reference<T, TId>' take the same state"
    )]
    [Arguments(
        "public bool HasValue => false;",
        "",
        "rule 3: 'Shop.Kernel.Reference<T, TId>' has no public instance bool property HasValue"
    )]
    [Arguments(
        "public bool HasValue => false;",
        "public static bool HasValue => false;",
        "has no public instance bool property HasValue"
    )]
    [Arguments(
        "public bool TryGetValue(out Unloaded<TId> value)",
        "public bool Probe(out Unloaded<TId> value)",
        "no public instance bool TryGetValue(out Shop.Kernel.Unloaded<TId>) for its key-only state"
    )]
    [Arguments(
        "public bool TryGetValue(out Loaded<T> value)",
        "private bool TryGetValue(out Loaded<T> value)",
        "no public instance bool TryGetValue(out Shop.Kernel.Loaded<T>) for its loaded state"
    )]
    public async Task ADeclaredTypeThatBreaksARuleOfTheShapeIsTorp0069AndStillGeneratesTheRest(
        string original,
        string replacement,
        string expected
    )
    {
        var kernel = ShopKernel.Kernel(States + Valid.Replace(original, replacement));

        await Assert.That(Valid.Replace(original, replacement)).IsNotEqualTo(Valid);

        var (run, output) = Run(Domain, kernel);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains(expected);

        // The refused mapping is skipped; the registry and the other mapping still compile.
        await Assert.That(Errors(output)).IsEmpty();
        await Assert
            .That(run.GeneratedTrees.Any(tree => tree.FilePath.Contains("CustomerMapping.g.cs")))
            .IsTrue();
    }

    [Test]
    public async Task ATypeThatIsNotAccessibleFromTheInfrastructureIsTorp0069Rule0()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(
                States
                    + Valid.Replace(
                        "public readonly struct Reference<T, TId>",
                        "internal readonly struct Reference<T, TId>"
                    )
            )
        );

        var run = Generate(domain);

        await Assert.That(run.Run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run.Run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains(
                "rule 0: 'Shop.Kernel.Reference<T, TId>' is not accessible from this assembly"
            );
    }

    [Test]
    public async Task AnInternalTypeIsAccessibleWhenTheDomainMakesItsInternalsVisible()
    {
        const string visible =
            "[assembly: System.Runtime.CompilerServices.InternalsVisibleTo(\"Shop.Persistence\")]\nnamespace Shop;";

        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain.Replace("namespace Shop;", visible),
            ShopKernel.Kernel(
                States
                    + Valid.Replace(
                        "public readonly struct Reference<T, TId>",
                        "internal readonly struct Reference<T, TId>"
                    )
            )
        );

        var run = Generate(domain);

        await Assert.That(Ids(run.Run)).IsEmpty();
        await Assert.That(string.Join("\n", Errors(run.Output))).IsEmpty();
    }

    [Test]
    public async Task AStateTypeWithoutItsContentPropertyIsTorp0069()
    {
        const string states = """
            public readonly struct Loaded<T>
                where T : class
            {
                public Loaded(T target) { }
            }

            public readonly record struct Unloaded<TId>(TId Key)
                where TId : notnull;
            """;

        var (run, _) = Run(Domain, ShopKernel.Kernel(states + Valid));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("has 0 public instance properties of type T");
    }

    [Test]
    public async Task AStateTypeThatIsNoStateIsTorp0069()
    {
        var (run, _) = Run(
            Domain,
            ShopKernel.Kernel(States + Valid.Replace("Loaded<T>? loaded", "string loaded"))
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("which is not a state type");
    }

    [Test]
    public async Task TheUnionMembersProviderFormIsTorp0069()
    {
        const string provider = """
            public readonly struct Reference<T, TId>
                where T : class
                where TId : notnull, IEquatable<TId>
            {
                public interface IUnionMembers { }

                public bool HasValue => false;
            }
            """;

        var (run, _) = Run(Domain, ShopKernel.Kernel(States + provider));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("IUnionMembers provider form");
    }

    [Test]
    [Arguments(
        "Reference<>",
        "public readonly struct Reference<T> where T : class { public Reference(Loaded<T>? l) { } public Reference(Unloaded<int>? u) { } }",
        "has 1 type parameters, not 2"
    )]
    [Arguments(
        "Reference<,,>",
        "public readonly struct Reference<T, TId, TExtra> where T : class where TId : notnull { public Reference(Loaded<T>? l) { } public Reference(Unloaded<TId>? u) { } }",
        "has 3 type parameters, not 2"
    )]
    public async Task ADeclaredTypeWithAnotherArityIsTorp0069(
        string type,
        string declaration,
        string expected
    )
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(States + declaration)
        );

        var run = Generate(
            domain,
            declaration: $"[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.{type}))]"
        );

        await Assert.That(Ids(run.Run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains(expected);
    }

    [Test]
    public async Task AClosedTypeInTheAttributeIsTorp0069()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(States + Valid)
        );

        var run = Generate(
            domain,
            declaration: "[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Reference<Shop.Customer, System.Guid>))]"
        );

        await Assert.That(Ids(run.Run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);

        await Assert
            .That(
                run.Run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("is a closed type; name the open definition");
    }

    [Test]
    [Arguments("[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Missing<,>))]")]
    [Arguments("[assembly: Torpor.Mapping.ReferenceType()]")]
    [Arguments("[assembly: Torpor.Mapping.ReferenceType(null)]")]
    [Arguments("[assembly: Torpor.Mapping.ReferenceType(typeof(int[]))]")]
    public async Task AHalfTypedDeclarationIsRefusedWithoutThrowingAndStillCompiles(
        string declaration
    )
    {
        var run = Generate(GeneratorHarness.CompileReferenceAssembly(Domain), declaration);

        await Assert.That(run.Run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run.Run)).IsEquivalentTo(["TORP0069"], CollectionOrdering.Matching);
        await Assert
            .That(
                run.Run.GeneratedTrees.Any(tree => tree.FilePath.Contains("CustomerMapping.g.cs"))
            )
            .IsTrue();
    }

    [Test]
    public async Task ATargetThatDoesNotImplementTheKernelsInterfaceIsTorp0070OnTheCall()
    {
        var (run, output) = Run(
            KeyedDomain.Replace(
                "public sealed class Customer : IIdentified<Guid>",
                "public sealed class Customer"
            ),
            ShopKernel.Documented,
            ShopKernel.UnionPolyfill
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0070"], CollectionOrdering.Matching);

        var message = run
            .Diagnostics.Single()
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert
            .That(message)
            .Contains(
                "'Shop.Customer' does not satisfy the constraint 'where T : Shop.Kernel.IIdentified<System.Guid>'"
            );
        await Assert.That(message).Contains("of the reference 'Customer'");

        await Assert
            .That(
                run.Diagnostics.Single()
                    .Location.SourceTree!.GetText()
                    .ToString(run.Diagnostics.Single().Location.SourceSpan)
            )
            .Contains("ManyToOne<Customer, Guid>(\"_customer\")");

        await Assert.That(Errors(output).Where(error => !error.Contains("OrderMapping"))).IsEmpty();
    }

    [Test]
    public async Task AKeyOfAnotherKindThanTheTypeRequiresIsTorp0070()
    {
        var kernel = ShopKernel.Kernel(
            States
                + Valid.Replace(
                    "where TId : notnull, IEquatable<TId>",
                    "where TId : struct, IEquatable<TId>"
                )
        );

        var mappings = Mappings
            .Replace("ManyToOne<Customer, Guid>", "ManyToOne<Customer, string>")
            .Replace(
                "Table(\"customers\");\n        Id<Guid>(\"_id\");",
                "Table(\"customers\");\n        Id<string>(\"_id\");"
            );

        var (run, _) = Run(
            Domain.Replace(
                "public sealed class Customer\n{\n    private Guid _id;",
                "public sealed class Customer\n{\n    private string _id = \"\";"
            ),
            kernel,
            mappings: mappings
        );

        await Assert.That(Ids(run)).Contains("TORP0070");
    }

    [Test]
    public async Task AUnionWhoseConstructorsTakeNonNullableStatesIsTorp0071AndStillGenerates()
    {
        var union = Valid
            .Replace(
                "public readonly struct Reference<T, TId>",
                "[System.Runtime.CompilerServices.Union]\npublic readonly struct Reference<T, TId> : System.Runtime.CompilerServices.IUnion"
            )
            .Replace("Loaded<T>? loaded", "Loaded<T> loaded")
            .Replace("Unloaded<TId>? unloaded", "Unloaded<TId> unloaded")
            .Replace(
                "public bool HasValue => false;",
                "public bool HasValue => false;\n    public object? Value => null;"
            );

        var (run, output) = Run(
            Domain,
            ShopKernel.Kernel(States + union),
            ShopKernel.UnionPolyfill
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0071"], CollectionOrdering.Matching);
        await Assert.That(run.Diagnostics.Single().Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert.That(Errors(output)).IsEmpty();
        await Assert.That(PersistenceOf(run, "OrderMapping")).Contains("Customer(");
    }

    [Test]
    public async Task ANullableUnionIsNotWarnedAbout()
    {
        var (run, _) = Run(KeyedDomain, ShopKernel.Documented, ShopKernel.UnionPolyfill);

        await Assert.That(Ids(run)).DoesNotContain("TORP0071");
    }

    [Test]
    public async Task EditingAnUnrelatedFileKeepsTheResolvedMappingsCached()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(States + Valid)
        );
        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Other; public sealed class Unrelated { }")
        );

        var result = GeneratorHarness
            .Driver()
            .RunGenerators(compilation)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single()
            .TrackedSteps[Torpor.Generators.Mapping.MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        await Assert.That(result).IsNotEmpty();

        await Assert
            .That(
                result.All(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task EditingOnlyTheDeclarationReRunsTheMappingsThatUseItAndGeneratesWithTheNewType()
    {
        var kernel = ShopKernel.Kernel(
            States
                + Valid
                + Valid
                    .Replace("Reference<T, TId>", "Other<T, TId>")
                    .Replace("public Reference(", "public Other(")
        );
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain, kernel);
        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings);

        var declaration = compilation.SyntaxTrees.Single(tree =>
            tree.FilePath == GeneratorHarness.DeclarationFile
        );
        var edited = compilation.ReplaceSyntaxTree(
            declaration,
            CSharpSyntaxTree.ParseText(
                ShopKernel.Declaration.Replace("Reference<,>", "Other<,>"),
                (CSharpParseOptions)declaration.Options,
                GeneratorHarness.DeclarationFile
            )
        );

        var first = GeneratorHarness.Driver().RunGenerators(compilation);
        var result = first.RunGenerators(edited).GetRunResult();
        var steps = result.Results.Single().TrackedSteps;

        await Assert
            .That(
                steps[Torpor.Generators.Mapping.MappingPipeline.ReferenceTypeStep]
                    .SelectMany(step => step.Outputs)
                    .Select(output => output.Reason)
            )
            .Contains(IncrementalStepRunReason.Modified);

        // The mapping that uses it is resolved again; the one without references is not.
        await Assert
            .That(
                steps[Torpor.Generators.Mapping.MappingPipeline.ResolveStep]
                    .SelectMany(step => step.Outputs)
                    .Select(output => output.Reason)
            )
            .Contains(IncrementalStepRunReason.Modified);

        await Assert
            .That(PersistenceOf(result, "OrderMapping"))
            .Contains("global::Shop.Kernel.Other<global::Shop.Customer, global::System.Guid>");
    }

    [Test]
    public async Task MovingTheDeclarationWithoutChangingItReRunsNoMapping()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(States + Valid)
        );
        var compilation = GeneratorHarness.CompilationAgainst(domain, Mappings);

        var declaration = compilation.SyntaxTrees.Single(tree =>
            tree.FilePath == GeneratorHarness.DeclarationFile
        );
        var moved = compilation.ReplaceSyntaxTree(
            declaration,
            CSharpSyntaxTree.ParseText(
                "\n\n\n" + ShopKernel.Declaration,
                (CSharpParseOptions)declaration.Options,
                GeneratorHarness.DeclarationFile
            )
        );

        var result = GeneratorHarness
            .Driver()
            .RunGenerators(compilation)
            .RunGenerators(moved)
            .GetRunResult()
            .Results.Single();

        var reasons = result
            .TrackedSteps[Torpor.Generators.Mapping.MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        // Cached: the resolution did not even run again (Unchanged would mean it ran and gave the same).
        await Assert.That(reasons).IsNotEmpty();
        await Assert
            .That(reasons.All(reason => reason is IncrementalStepRunReason.Cached))
            .IsTrue();
    }

    [Test]
    public async Task ANewConstraintTheTargetDoesNotMeetIsTorp0070()
    {
        var kernel = ShopKernel.Kernel(
            States + Valid.Replace("where T : class", "where T : class, new()")
        );
        var domain = Domain.Replace(
            "public sealed class Customer\n{",
            "public sealed class Customer\n{\n    public Customer(int unused) { }\n"
        );

        var (run, _) = Run(domain, kernel);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0070"], CollectionOrdering.Matching);
        await Assert
            .That(
                run.Diagnostics.Single()
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("has no public parameterless constructor");
    }

    [Test]
    public async Task TheUnmanagedConstraintIsCheckedApartFromStruct()
    {
        var kernel = ShopKernel.Kernel(
            States
                + Valid.Replace(
                    "where TId : notnull, IEquatable<TId>",
                    "where TId : unmanaged, IEquatable<TId>"
                )
        );

        var mappings = Mappings
            .Replace("ManyToOne<Customer, Guid>", "ManyToOne<Customer, string>")
            .Replace(
                "Table(\"customers\");\n        Id<Guid>(\"_id\");",
                "Table(\"customers\");\n        Id<string>(\"_id\");"
            );

        var (run, _) = Run(
            Domain.Replace(
                "public sealed class Customer\n{\n    private Guid _id;",
                "public sealed class Customer\n{\n    private string _id = \"\";"
            ),
            kernel,
            mappings: mappings
        );

        await Assert.That(Ids(run)).Contains("TORP0070");
        await Assert
            .That(
                run.Diagnostics.First(diagnostic => diagnostic.Id == "TORP0070")
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .Contains("is not an unmanaged type");

        // A Guid is unmanaged and is a struct: both constraints hold.
        var (clean, _) = Run(Domain, kernel);

        await Assert.That(Ids(clean)).IsEmpty();
    }

    [Test]
    public async Task ACollectionsBackReferenceIsClosedWithTheSameConstraintsAndTheChildReportsOnce()
    {
        var mappings = Mappings.Replace(
            "                Id<Guid>(\"_id\");\n            }\n        }\n\n        public sealed class OrderMapping",
            "                Id<Guid>(\"_id\");\n                OneToMany<Order>(\"_orders\").Inverse(\"_customer\");\n            }\n        }\n\n        public sealed class OrderMapping"
        );

        // Customer does not implement the kernel's interface: the child's reference is TORP0070, and
        // the collection that names it is rejected without a second diagnostic.
        var (run, _) = Run(
            KeyedDomain.Replace(
                "public sealed class Customer : IIdentified<Guid>",
                "public sealed class Customer"
            ),
            ShopKernel.Documented,
            ShopKernel.UnionPolyfill,
            mappings
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0070"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ARefusedDeclarationIsReportedOnceAtTheAttributeNotOnEveryMapping()
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            Domain,
            ShopKernel.Kernel(States + Valid.Replace("public bool HasValue => false;", ""))
        );

        var extra = Mappings.Replace(
            "public sealed class OrderMapping",
            "public sealed class SecondMapping : ClassMapping<Order>\n{\n    public SecondMapping() { Table(\"second\"); Id<Guid>(\"_id\"); ManyToOne<Customer, Guid>(\"_customer\"); }\n}\n\npublic sealed class OrderMapping"
        );

        var run = Generate(domain, mappings: extra);

        await Assert.That(Ids(run.Run)).Contains("TORP0069");
        await Assert.That(Ids(run.Run).Count(id => id == "TORP0069")).IsEqualTo(1);

        await Assert
            .That(
                run.Run.Diagnostics.Single(diagnostic =>
                    diagnostic.Id == "TORP0069"
                ).Location.SourceTree!.FilePath
            )
            .IsEqualTo(GeneratorHarness.DeclarationFile);
    }

    private static (Microsoft.CodeAnalysis.GeneratorDriverRunResult Run, Compilation Output) Run(
        string domainSource,
        string kernel,
        string? polyfill = null,
        string mappings = Mappings
    )
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(
            domainSource,
            polyfill is null ? kernel : kernel + "\n" + polyfill
        );

        var result = Generate(domain, mappings: mappings);

        return (result.Run, result.Output);
    }

    private static (
        Microsoft.CodeAnalysis.GeneratorDriverRunResult Run,
        Compilation Output
    ) Generate(
        MetadataReference domain,
        string? declaration = ShopKernel.Declaration,
        MetadataReference? also = null,
        string mappings = Mappings,
        System.Func<CSharpCompilationOptions, CSharpCompilationOptions>? options = null
    )
    {
        var compilation = GeneratorHarness.CompilationDeclaring(domain, declaration, mappings);

        if (also is not null)
        {
            compilation = compilation.AddReferences(also);
        }

        if (options is not null)
        {
            compilation = compilation.WithOptions(options(compilation.Options));
        }

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }

    private static string PersistenceOf(GeneratorDriverRunResult run, string mapping) =>
        run.GeneratedTrees.Single(tree => tree.FilePath.Contains(mapping + ".g.cs")).ToString();

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Errors(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
