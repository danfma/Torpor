using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Projections.Reading;

namespace Torpor.Generators.Tests.Docs;

/// <summary>
/// Keeps the user guide's diagnostics reference (<c>docs/guide/diagnostics-reference.md</c>) honest:
/// every rule the generator declares, and every rule its release files list, has exactly one entry,
/// titled as its descriptor is, and the page documents no other id. The project copies the page and
/// the release files next to the test assembly.
/// </summary>
public sealed partial class DiagnosticsReferenceTests
{
    private static readonly string Docs = Path.Combine(AppContext.BaseDirectory, "Docs");

    [Test]
    public async Task EveryDescriptorHasExactlyOneEntryWithItsTitle()
    {
        var entries = Entries();

        foreach (var descriptor in Descriptors())
        {
            var titles = entries
                .Where(entry => entry.Id == descriptor.Id)
                .Select(entry => entry.Title)
                .ToList();

            await Assert.That(titles).Count().IsEqualTo(1).Because(descriptor.Id);
            await Assert
                .That(titles[0])
                .IsEqualTo(descriptor.Title.ToString(CultureInfo.InvariantCulture))
                .Because(descriptor.Id);
        }
    }

    [Test]
    public async Task ThePageDocumentsExactlyTheReleasedRules()
    {
        var documented = Entries().Select(entry => entry.Id).Order().ToList();
        var released = ReleasedRules().Order().ToList();

        await Assert.That(documented).IsEquivalentTo(released);
        await Assert.That(documented.Distinct().Count()).IsEqualTo(documented.Count);
    }

    [Test]
    public async Task TheReleasedRulesAreTheDeclaredDescriptors()
    {
        var declared = Descriptors().Select(descriptor => descriptor.Id).Order().ToList();

        await Assert.That(declared).IsEquivalentTo(ReleasedRules().Order().ToList());
    }

    private static List<(string Id, string Title)> Entries() =>
        [
            .. File.ReadLines(Path.Combine(Docs, "diagnostics-reference.md"))
                .Select(line => Heading().Match(line))
                .Where(match => match.Success)
                .Select(match => (match.Groups[1].Value, match.Groups[2].Value)),
        ];

    /// <summary>The ids the release files add and do not remove, from both files.</summary>
    private static List<string> ReleasedRules()
    {
        var added = new List<string>();
        var removed = new List<string>();

        foreach (
            var file in new[] { "AnalyzerReleases.Shipped.md", "AnalyzerReleases.Unshipped.md" }
        )
        {
            var target = added;

            foreach (var line in File.ReadLines(Path.Combine(Docs, file)))
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    target = line.Contains("Removed", StringComparison.Ordinal) ? removed : added;
                }

                var row = ReleaseRow().Match(line);

                if (row.Success)
                {
                    target.Add(row.Groups[1].Value);
                }
            }
        }

        return [.. added.Except(removed)];
    }

    private static List<DiagnosticDescriptor> Descriptors() =>
        [
            .. new[]
            {
                typeof(MappingDiagnostics),
                typeof(ProjectionDiagnostics),
                typeof(ContextDiagnostics),
            }
                .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static))
                .Where(field => field.FieldType == typeof(DiagnosticDescriptor))
                .Select(field => (DiagnosticDescriptor)field.GetValue(null)!),
        ];

    [GeneratedRegex(@"^### (TORP\d{4}): (.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(TORP\d{4})\s*\|")]
    private static partial Regex ReleaseRow();
}
