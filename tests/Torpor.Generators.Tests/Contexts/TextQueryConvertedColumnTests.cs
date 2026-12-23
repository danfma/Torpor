using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// A function reads what a column stores, which for a column with a converter is not what the
/// query's values are (ADR-0023, Amendment 6).
/// </summary>
public sealed class TextQueryConvertedColumnTests
{
    private const string Converter = """
        public sealed class MarkConverter : IValueConverter<string, string>
        {
            public static string ToProvider(string value) => "mark:" + value;

            public static string FromProvider(string value) => value.Substring(5);
        }

        public sealed class CustomerMapping
        """;

    private static readonly string Mappings = ContextSources
        .Mappings.Replace("public sealed class CustomerMapping", Converter)
        .Replace(
            """Field<string?>("_notes");""",
            """Field<string?>("_notes").ConvertedBy<MarkConverter, string, string>();"""
        );

    [Test]
    [Arguments("o.Notes.StartsWith(p)")]
    [Arguments("o.Notes.ToLower() == p")]
    [Arguments("trim(o.Notes) == p")]
    [Arguments("like(o.Notes, p)")]
    [Arguments("lower(o.Notes ?? p) == p")]
    [Arguments("starts_with(p, o.Notes)")]
    [Arguments("coalesce(o.Notes, o.Total.Currency) == p")]
    [Arguments("(o.Notes ?? lower(o.Total.Currency)) == p")]
    [Arguments("coalesce(o.Notes, lower(p)) == p")]
    public async Task AFunctionOfAConvertedColumnIsRefused(string condition)
    {
        var (run, _) = Find(condition);

        var errors = run.Diagnostics.Where(found => found.Severity == DiagnosticSeverity.Error);

        await Assert.That(string.Join(" ", errors.Select(found => found.Id))).IsEqualTo("TORP0094");

        await Assert
            .That(errors.Single().GetMessage(CultureInfo.InvariantCulture))
            .Contains("stored through a converter");
    }

    /// <summary>length() would be refused as well, so it is not what to write.</summary>
    [Test]
    public async Task TheLengthOfAConvertedColumnIsNotSuggestedAsAFunction()
    {
        var (run, _) = Find("o.Notes.Length == null");

        var errors = run.Diagnostics.Where(found => found.Severity == DiagnosticSeverity.Error);

        await Assert
            .That(errors.Single().GetMessage(CultureInfo.InvariantCulture))
            .Contains(
                "'o.Notes.Length', which reads inside 'o.Notes', is not supported yet; compare the member itself, or read inside it in [Sql]"
            );
    }

    /// <summary>coalesce binds what meets its result as the column binds its values.</summary>
    [Test]
    [Arguments("(o.Notes ?? p) == p")]
    [Arguments("coalesce(o.Notes, \"x\") != p")]
    public async Task CoalesceOfAConvertedColumnIsTaken(string condition)
    {
        var (run, output) = Find(condition);

        var errors = run.Diagnostics.Where(found => found.Severity == DiagnosticSeverity.Error);

        await Assert.That(string.Join("\n", errors)).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Find(string condition) =>
        ContextHarness.RunMapped(
            Mappings,
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition.Replace("\"", "\\\"")} select o\")] public partial ValueTask<IList<Order>> Find(string p);"
            )
        );
}
