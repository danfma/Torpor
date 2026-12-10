using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The table of implicit numeric conversions a query parameter is checked against, held against
/// the compiler's own classification of every pair of the numeric types.
/// </summary>
public sealed class NumericConversionsTests
{
    private static readonly SpecialType[] Numerics =
    [
        SpecialType.System_SByte,
        SpecialType.System_Byte,
        SpecialType.System_Int16,
        SpecialType.System_UInt16,
        SpecialType.System_Int32,
        SpecialType.System_UInt32,
        SpecialType.System_IntPtr,
        SpecialType.System_UIntPtr,
        SpecialType.System_Int64,
        SpecialType.System_UInt64,
        SpecialType.System_Char,
        SpecialType.System_Single,
        SpecialType.System_Double,
        SpecialType.System_Decimal,
    ];

    [Test]
    public async Task TheTableIsTheCompilersImplicitNumericConversions()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources("");
        var types = Numerics.Select(compilation.GetSpecialType).ToList();

        var pairs = types
            .SelectMany(from => types.Select(to => (From: from, To: to)))
            .Where(pair => !SymbolEqualityComparer.Default.Equals(pair.From, pair.To))
            .ToList();

        var expected = pairs
            .Where(pair =>
                compilation.ClassifyConversion(pair.From, pair.To)
                    is { IsImplicit: true, IsNumeric: true }
            )
            .Select(Named)
            .ToList();

        var actual = pairs
            .Where(pair =>
                NumericConversions.IsImplicit(
                    TypeDisplay.Qualified(pair.From),
                    TypeDisplay.Qualified(pair.To)
                )
            )
            .Select(Named)
            .ToList();

        await Assert.That(expected.Count).IsGreaterThan(60);
        await Assert.That(string.Join(" ", actual)).IsEqualTo(string.Join(" ", expected));
    }

    [Test]
    public async Task ATypeDoesNotConvertToItselfNorATypeThatIsNotNumeric()
    {
        var odd = new List<(string From, string To)>
        {
            ("int", "int"),
            ("int", "string"),
            ("string", "int"),
            ("bool", "int"),
            ("int", "global::System.Int64"),
            ("", "long"),
        };

        await Assert
            .That(odd.Where(pair => NumericConversions.IsImplicit(pair.From, pair.To)))
            .IsEmpty();
    }

    private static string Named((INamedTypeSymbol From, INamedTypeSymbol To) pair) =>
        $"{TypeDisplay.Qualified(pair.From)}->{TypeDisplay.Qualified(pair.To)}";
}
