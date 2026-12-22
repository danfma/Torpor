using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The visibility of a subclass's columns class (ADR-0034, Section 5).</summary>
public sealed partial class TphEmissionTests
{
    /// <summary>The columns class holds the inherited descriptors too, so their types count.</summary>
    [Test]
    [Arguments("private Code _code;", "", "_code", "")]
    [Arguments("", "private Code _code;", "", "_code")]
    public async Task AnInternalValueTypeMakesTheSubclassColumnsInternal(
        string rootField,
        string subclassField,
        string rootMapped,
        string subclassMapped
    )
    {
        // One compilation, so that the generated code can name the internal type.
        var compilation = GeneratorHarness.CompilationWithDomainSources(
            $$"""
            #pragma warning disable CS0169

            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop;

            internal readonly record struct Code(string Value);

            internal sealed class CodeConverter : IValueConverter<Code, string>
            {
                public static string ToProvider(Code value) => value.Value;

                public static Code FromProvider(string value) => new(value);
            }

            public class Parcel
            {
                private int _id;
                {{rootField}}
            }

            public sealed class Crate : Parcel
            {
                {{subclassField}}
            }

            public sealed class ParcelMapping : ClassMapping<Parcel>
            {
                public ParcelMapping()
                {
                    Table("parcels");
                    Id<int>("_id");
                    Discriminator<string>("kind");
                    DiscriminatorValue("parcel");
                    {{ConvertedCode(rootMapped)}}
                }
            }

            public sealed class CrateMapping : SubclassMapping<Crate>
            {
                public CrateMapping()
                {
                    DiscriminatorValue("crate");
                    {{ConvertedCode(subclassMapped)}}
                }
            }
            """
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var columns = driver
            .GetRunResult()
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("CrateMapping.Columns.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        await Assert.That(columns).Contains("internal static class CrateColumns");
    }

    private static string ConvertedCode(string field) =>
        field.Length == 0
            ? ""
            : $"Field<Code>(\"{field}\").ConvertedBy<CodeConverter, string>().Column(\"code\");";
}
