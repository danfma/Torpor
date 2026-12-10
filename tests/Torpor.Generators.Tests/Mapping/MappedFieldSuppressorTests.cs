using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Torpor.Generators.Tests.Mapping;

public sealed class MappedFieldSuppressorTests
{
    private const string Domain = """
        public sealed class Ledger
        {
            private int _id;
            private int _mapped;
            private int _unmapped;
            public int Id => _id;
            public int Value => _mapped;
            public int Unmapped => _unmapped;
        }
        """;

    private const string Mapping = """
        public sealed class LedgerMapping : Torpor.Mapping.ClassMapping<Ledger>
        {
            public LedgerMapping()
            {
                Table("ledgers");
                Id<int>("_id");
                Field<int>("_mapped");
            }
        }
        """;

    [Test]
    public async System.Threading.Tasks.Task MappedWarningsAsErrorsAreSuppressedButUnmappedWarningsRemain()
    {
        var diagnostics = await Analyze(Domain, Mapping);
        var fields = diagnostics.Where(diagnostic => diagnostic.Id == "CS0649").ToArray();

        await Assert.That(fields.Length).IsEqualTo(3);

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_mapped").IsSuppressed)
            .IsTrue();

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_id").IsSuppressed)
            .IsTrue();

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_unmapped").IsSuppressed)
            .IsFalse();

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_unmapped").Severity)
            .IsEqualTo(DiagnosticSeverity.Error);

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();
    }

    [Test]
    public async System.Threading.Tasks.Task UnusedMappedFieldIsSuppressed()
    {
        var diagnostics = await Analyze(
            Domain.Replace("public int Value => _mapped;", ""),
            Mapping
        );

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0169" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsTrue();
    }

    [Test]
    [Arguments("IDE0044")]
    [Arguments("IDE0051")]
    [Arguments("IDE0052")]
    public async System.Threading.Tasks.Task EditorDiagnosticsOnlySuppressMappedFields(string id)
    {
        var diagnostics = await Analyze(Domain, Mapping, new FieldDiagnosticAnalyzer(id));
        var fields = diagnostics.Where(diagnostic => diagnostic.Id == id).ToArray();

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_mapped").IsSuppressed)
            .IsTrue();

        await Assert
            .That(fields.Single(diagnostic => FieldName(diagnostic) == "_unmapped").IsSuppressed)
            .IsFalse();
    }

    [Test]
    [Arguments("Field<long>(\"_mapped\");")]
    [Arguments("Field<int>(\"_missing\");")]
    [Arguments("Field<int>(name);")]
    [Arguments("Field<int>(")]
    [Arguments("Field<Missing>(\"_mapped\");")]
    [Arguments("if (true) Field<int>(\"_mapped\");")]
    public async System.Threading.Tasks.Task InvalidAndHalfTypedMappingsDoNotSuppressOrThrow(
        string call
    )
    {
        var diagnostics = await Analyze(Domain, Mapping.Replace("Field<int>(\"_mapped\");", call));

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsFalse();
    }

    [Test]
    public async System.Threading.Tasks.Task CoreWithoutLocalMappingCannotBeSuppressed()
    {
        var diagnostics = await Analyze(Domain, "");

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "CS0649")
                    .All(diagnostic => !diagnostic.IsSuppressed)
            )
            .IsTrue();
    }

    [Test]
    public async System.Threading.Tasks.Task GeneratedOutputHasNoUnsuppressedErrorsForMappedFields()
    {
        var domain = Domain
            .Replace("private int _unmapped;", "")
            .Replace("public int Unmapped => _unmapped;", "");

        var diagnostics = await Analyze(domain, Mapping);

        await Assert
            .That(
                diagnostics.Where(diagnostic =>
                    diagnostic.Severity == DiagnosticSeverity.Error && !diagnostic.IsSuppressed
                )
            )
            .IsEmpty();
    }

    [Test]
    public async System.Threading.Tasks.Task DeclaredOnOnlySuppressesTheFieldOnTheNamedBase()
    {
        const string domain = """
            public class Base
            {
                private int _mapped;
                public int Value => _mapped;
            }
            public sealed class Ledger : Base
            {
                private int _id;
                private int _mapped;
                public int Id => _id;
                public int Other => _mapped;
            }
            """;

        var diagnostics = await Analyze(
            domain,
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Field<int>(\"_mapped\").DeclaredOn<Base>();"
            )
        );

        var fields = diagnostics
            .Where(diagnostic => diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped")
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)
            .ToArray();

        await Assert.That(fields.Length).IsEqualTo(2);
        await Assert.That(fields[0].IsSuppressed).IsTrue();
        await Assert.That(fields[1].IsSuppressed).IsFalse();
    }

    [Test]
    public async System.Threading.Tasks.Task StaticAndUnrelatedFieldsAreNotSuppressed()
    {
        var domain =
            Domain.Replace("private int _mapped;", "private static int _mapped;")
            + "public class Other { private int _id; public int Id => _id; }";

        var diagnostics = await Analyze(domain, Mapping);

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsFalse();

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_id"
                    )
                    .Count(diagnostic => diagnostic.IsSuppressed)
            )
            .IsEqualTo(1);
    }

    [Test]
    public async System.Threading.Tasks.Task ClosedGenericBaseMappingSuppressesItsSourceField()
    {
        const string domain = """
            public class Base<T>
            {
                private T _mapped;
                public T Value => _mapped;
            }
            public sealed class Ledger : Base<int>
            {
                private int _id;
                public int Id => _id;
            }
            """;

        var diagnostics = await Analyze(
            domain,
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Field<int>(\"_mapped\").DeclaredOn<Base<int>>();"
            )
        );

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsTrue();
    }

    [Test]
    public async System.Threading.Tasks.Task ConstantNamedArgumentsAndAliasesAreReadSemantically()
    {
        var mapping = Mapping
            .Replace("Torpor.Mapping.ClassMapping<Ledger>", "MappingBase")
            .Replace("Field<int>(\"_mapped\");", "Field<int>(field: FieldName);")
            .Replace(
                "public LedgerMapping()",
                "private const string FieldName = \"_mapped\"; public LedgerMapping()"
            );

        var diagnostics = await Analyze(
            Domain,
            "using MappingBase = Torpor.Mapping.ClassMapping<Ledger>;" + mapping
        );

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsTrue();
    }

    [Test]
    public async System.Threading.Tasks.Task PropertySelectorsDoNotClaimHandWrittenBackingFields()
    {
        var diagnostics = await Analyze(
            Domain,
            Mapping.Replace("Field<int>(\"_mapped\");", "Property(entity => entity.Value);")
        );

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsFalse();
    }

    [Test]
    public async System.Threading.Tasks.Task ComponentColumnsAndCollectionFieldsAreMapped()
    {
        const string domain = """
            public struct Amount : System.IEquatable<Amount>
            {
                private int _value;
                public int Value => _value;
                public bool Equals(Amount other) => _value == other._value;
            }
            public sealed class Ledger
            {
                private int _id;
                private Amount _amount;
                private System.Collections.Generic.IList<Child> _children;
                public int Id => _id;
                public Amount Amount => _amount;
                public System.Collections.Generic.IList<Child> Children => _children;
            }
            public sealed class Child { public int Id { get; private set; } }
            """;

        var mapping =
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Component<Amount>(\"_amount\", amount => amount.Field<int>(\"_value\")); OneToMany<Child>(\"_children\").Key(\"ledger_id\").Cascade(Torpor.Mapping.Cascade.All | Torpor.Mapping.Cascade.DeleteOrphans);"
            )
            + """
                public sealed class ChildMapping : Torpor.Mapping.ClassMapping<Child>
                {
                    public ChildMapping() { Table("children"); Id<int>("<Id>k__BackingField"); }
                }
                """;

        var diagnostics = await Analyze(domain, mapping, new FieldDiagnosticAnalyzer("IDE0044"));

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();

        await Assert
            .That(diagnostics.Where(diagnostic => diagnostic.Id == "IDE0044").Count())
            .IsEqualTo(4);

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "IDE0044")
                    .All(diagnostic => diagnostic.IsSuppressed)
            )
            .IsTrue();

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "CS0649")
                    .All(diagnostic => diagnostic.IsSuppressed)
            )
            .IsTrue();

        await Assert
            .That(
                diagnostics.Where(diagnostic =>
                    diagnostic.Severity == DiagnosticSeverity.Error && !diagnostic.IsSuppressed
                )
            )
            .IsEmpty();
    }

    [Test]
    public async System.Threading.Tasks.Task MultipleVariablesDoNotHideAnUnmappedSibling()
    {
        var domain = Domain.Replace(
            "private int _mapped;\n    private int _unmapped;",
            "private int _mapped, _unmapped;"
        );

        var diagnostics = await Analyze(domain, Mapping);

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped"
                    )
                    .IsSuppressed
            )
            .IsTrue();

        await Assert
            .That(
                diagnostics
                    .Single(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_unmapped"
                    )
                    .IsSuppressed
            )
            .IsFalse();
    }

    [Test]
    [Arguments("Field<int>();")]
    [Arguments("Field<>(\"_mapped\");")]
    [Arguments("Field<int>(\"_mapped\").DeclaredOn<Missing>();")]
    [Arguments("Property(entity => entity.);")]
    public async System.Threading.Tasks.Task RefusedInputProducesNoBrokenGeneratedTrees(string call)
    {
        var mapping = Mapping.Replace("Field<int>(\"_mapped\");", call);
        var compilation = GeneratorHarness.CompilationWithDomainSources(Domain, mapping);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var result = driver.GetRunResult();
        var diagnostics = await Analyze(Domain, mapping);

        await Assert.That(result.Results.All(result => result.Exception is null)).IsTrue();
        await Assert.That(result.GeneratedTrees).IsEmpty();
        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "CS0649")
                    .All(diagnostic => !diagnostic.IsSuppressed)
            )
            .IsTrue();
    }

    private static string FieldName(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);

    private static async System.Threading.Tasks.Task<ImmutableArray<Diagnostic>> Analyze(
        string domain,
        string mapping,
        DiagnosticAnalyzer? analyzer = null
    )
    {
        var compilation = GeneratorHarness
            .CompilationWithDomainSources(domain, mapping)
            .WithOptions(
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    generalDiagnosticOption: ReportDiagnostic.Error
                )
            );

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var analyzers = analyzer is null
            ? ImmutableArray.Create<DiagnosticAnalyzer>(new MappedFieldSuppressor())
            : ImmutableArray.Create<DiagnosticAnalyzer>(new MappedFieldSuppressor(), analyzer);

        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: true
        );

        return await output.WithAnalyzers(analyzers, options).GetAllDiagnosticsAsync();
    }
}
