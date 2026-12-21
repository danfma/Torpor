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
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Docs;

/// <summary>
/// Keeps the user guide's diagnostics reference (<c>docs/guide/diagnostics-reference.md</c>) honest:
/// every rule the generator declares, and every rule its release files list, has exactly one entry,
/// with its descriptor's title, message, severity and category, and the page documents no other id.
/// The release files carry the same title, severity and category, and the page's suppression
/// table is <see cref="MappedFieldSuppressor"/>'s own. The project copies the page and
/// the release files next to the test assembly.
/// </summary>
public sealed partial class DiagnosticsReferenceTests
{
    private static readonly string Docs = Path.Combine(AppContext.BaseDirectory, "Docs");

    [Test]
    public async Task EveryDescriptorHasExactlyOneEntryThatSaysWhatItSays()
    {
        var entries = Entries();

        foreach (var descriptor in Descriptors())
        {
            var matching = entries.Where(entry => entry.Id == descriptor.Id).ToList();

            await Assert.That(matching).Count().IsEqualTo(1).Because(descriptor.Id);

            var entry = matching[0];

            await Assert
                .That(entry.Title)
                .IsEqualTo(descriptor.Title.ToString(CultureInfo.InvariantCulture))
                .Because(descriptor.Id);
            await Assert
                .That(entry.Message)
                .IsEqualTo(Displayed(descriptor.MessageFormat))
                .Because(descriptor.Id);
            await Assert
                .That(entry.Severity)
                .IsEqualTo(descriptor.DefaultSeverity.ToString())
                .Because(descriptor.Id);
            await Assert.That(entry.Category).IsEqualTo(descriptor.Category).Because(descriptor.Id);
        }
    }

    [Test]
    public async Task TheReleaseFilesCarryEachDescriptorsTitleSeverityAndCategory()
    {
        var rows = ReleaseRows();

        foreach (var descriptor in Descriptors())
        {
            var row = rows.Single(row => row.Id == descriptor.Id);

            await Assert
                .That(row.Notes)
                .IsEqualTo(descriptor.Title.ToString(CultureInfo.InvariantCulture))
                .Because(descriptor.Id);
            await Assert
                .That(row.Severity)
                .IsEqualTo(descriptor.DefaultSeverity.ToString())
                .Because(descriptor.Id);
            await Assert.That(row.Category).IsEqualTo(descriptor.Category).Because(descriptor.Id);
        }
    }

    [Test]
    public async Task TheSuppressionTableIsTheSuppressorsOwn()
    {
        var documented = SuppressionRows().Order().ToList();
        var declared = new MappedFieldSuppressor()
            .SupportedSuppressions.Select(suppression =>
                $"{suppression.Id}|{suppression.SuppressedDiagnosticId}|{suppression.Justification.ToString(CultureInfo.InvariantCulture)}"
            )
            .Order()
            .ToList();

        await Assert.That(documented).IsEquivalentTo(declared, CollectionOrdering.Matching);
    }

    [Test]
    public async Task ThePageDocumentsExactlyTheReleasedRules()
    {
        var documented = Entries().Select(entry => entry.Id).Order().ToList();
        var released = ReleasedRules().Order().ToList();

        await Assert.That(documented).IsEquivalentTo(released, CollectionOrdering.Matching);
        await Assert.That(documented.Distinct().Count()).IsEqualTo(documented.Count);
    }

    [Test]
    public async Task TheReleasedRulesAreTheDeclaredDescriptors()
    {
        var declared = Descriptors().Select(descriptor => descriptor.Id).Order().ToList();

        await Assert
            .That(declared)
            .IsEquivalentTo(ReleasedRules().Order().ToList(), CollectionOrdering.Matching);
    }

    /// <summary>
    /// The entries of the page: a heading, then the severity and category line and the quoted
    /// message, as the page writes them.
    /// </summary>
    private static List<Entry> Entries()
    {
        var entries = new List<Entry>();

        foreach (var line in File.ReadLines(Path.Combine(Docs, "diagnostics-reference.md")))
        {
            var heading = Heading().Match(line);

            if (heading.Success)
            {
                entries.Add(new Entry(heading.Groups[1].Value, heading.Groups[2].Value));

                continue;
            }

            if (entries.Count == 0)
            {
                continue;
            }

            var entry = entries[^1];
            var kind = Kind().Match(line);
            var message = Message().Match(line);

            if (kind.Success && entry.Severity is null)
            {
                entry.Severity = kind.Groups[1].Value;
                entry.Category = kind.Groups[2].Value;
            }
            else if (message.Success && entry.Message is null)
            {
                entry.Message = message.Groups[1].Value;
            }
        }

        return entries;
    }

    /// <summary>A message format as the page shows it: the escaped braces of the format written once.</summary>
    private static string Displayed(LocalizableString format) =>
        format
            .ToString(CultureInfo.InvariantCulture)
            .Replace("{{", "{", StringComparison.Ordinal)
            .Replace("}}", "}", StringComparison.Ordinal);

    /// <summary>The rows of the page's suppression table, as <c>id|suppressed id|justification</c>.</summary>
    private static List<string> SuppressionRows() =>
        [
            .. File.ReadLines(Path.Combine(Docs, "diagnostics-reference.md"))
                .Select(line => SuppressionRow().Match(line))
                .Where(match => match.Success)
                .Select(match =>
                    $"{match.Groups[1].Value}|{match.Groups[2].Value}|{match.Groups[3].Value}"
                ),
        ];

    /// <summary>The ids the release files add and do not remove, from both files.</summary>
    private static List<string> ReleasedRules()
    {
        var removed = ReleaseRows(removed: true).Select(row => row.Id);

        return [.. ReleaseRows().Select(row => row.Id).Except(removed)];
    }

    /// <summary>The rows of the release files' "New Rules" tables, or of their "Removed Rules" tables.</summary>
    private static List<ReleaseRow> ReleaseRows(bool removed = false)
    {
        var rows = new List<ReleaseRow>();

        foreach (
            var file in new[] { "AnalyzerReleases.Shipped.md", "AnalyzerReleases.Unshipped.md" }
        )
        {
            var inRemoved = false;

            foreach (var line in File.ReadLines(Path.Combine(Docs, file)))
            {
                if (line.StartsWith("### ", StringComparison.Ordinal))
                {
                    inRemoved = line.Contains("Removed", StringComparison.Ordinal);
                }

                var row = ReleaseLine().Match(line);

                if (row.Success && inRemoved == removed)
                {
                    rows.Add(
                        new ReleaseRow(
                            row.Groups[1].Value,
                            row.Groups[2].Value,
                            row.Groups[3].Value,
                            row.Groups[4].Value
                        )
                    );
                }
            }
        }

        return rows;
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

    [GeneratedRegex(@"^(Error|Warning|Info), `([^`]+)`\.")]
    private static partial Regex Kind();

    [GeneratedRegex(@"^> `(.*)`$")]
    private static partial Regex Message();

    [GeneratedRegex(@"^(TORP\d{4})\s*\|\s*([^|]+?)\s*\|\s*(\w+)\s*\|\s*(.+?)\s*$")]
    private static partial Regex ReleaseLine();

    [GeneratedRegex(@"^\| (TORPS\d{4}) \| (\w+) \| (.+) \|$")]
    private static partial Regex SuppressionRow();

    private sealed class Entry(string id, string title)
    {
        public string Id { get; } = id;

        public string Title { get; } = title;

        public string? Severity { get; set; }

        public string? Category { get; set; }

        public string? Message { get; set; }
    }

    private sealed record ReleaseRow(string Id, string Category, string Severity, string Notes);
}
