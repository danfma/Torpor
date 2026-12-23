using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>The criteria calls generated for the functions of <c>[Query]</c> (ADR-0023, Decision 9).</summary>
public sealed class TextQueryFunctionTests
{
    private const string Declarations = """
        [SqlFunction("ext.unaccent", typeof(string), typeof(string))]
        [SqlFunction("public.similar", typeof(bool), typeof(string), typeof(string))]
        [SqlFunction("widen", typeof(long), typeof(int), typeof(long))]
        [SqlFunction("narrow", typeof(int), typeof(string), typeof(short), typeof(byte), typeof(sbyte), typeof(uint))]
        public sealed partial class TradingSession;
        """;

    private const string Orders = "global::Shop.Persistence.OrderColumns";
    private const string F = "global::Torpor.Sessions.Queries.Criteria.Functions";
    private const string R = "global::Torpor.Sessions.Queries.Criteria.Restrictions";
    private const string Value = F + ".Value<global::Shop.Order, string>";

    [Test]
    [Arguments("o.Notes.ToLower() == p", "lower(o.Notes) == p", F + ".Lower(Notes).Eq(@p)")]
    [Arguments("o.Notes.ToUpper() != p", "upper(o.Notes) != p", F + ".Upper(Notes).Ne(@p)")]
    [Arguments("o.Notes.StartsWith(p)", "starts_with(o.Notes, p)", R + ".StartsWith(Notes, V(@p))")]
    [Arguments(
        "(o.Notes ?? p) == p",
        "coalesce(o.Notes, p) == p",
        F + ".Coalesce(Notes, @p).Eq(@p)"
    )]
    public async Task AMemberAndItsSqlStyleTwinAreTheSameCall(
        string member,
        string function,
        string call
    )
    {
        var expected =
            $".Where({call.Replace("Notes", Orders + ".Notes").Replace("V(", Value + "(")})";

        await Assert.That(WhereOf(member, "string p")).IsEqualTo(expected);
        await Assert.That(WhereOf(function, "string p")).IsEqualTo(expected);
    }

    [Test]
    [Arguments("o.Notes.EndsWith(p)", R + ".EndsWith(N, V(@p))")]
    [Arguments("o.Notes.Contains(p)", R + ".Contains(N, V(@p))")]
    [Arguments("like(o.Notes, p)", R + ".Like(N, V(@p))")]
    [Arguments("trim(o.Notes) == p", F + ".Trim(N).Eq(@p)")]
    [Arguments("p == trim(o.Notes)", F + ".Trim(N).Eq(@p)")]
    [Arguments("lower(o.Notes) == null", F + ".Lower(N).IsNull()")]
    [Arguments("o.Notes.ToLower().StartsWith(p)", R + ".StartsWith(" + F + ".Lower(N), V(@p))")]
    [Arguments("starts_with(o.Notes, lower(p))", R + ".StartsWith(N, " + F + ".Lower(V(@p)))")]
    [Arguments("o.Notes.StartsWith(\\\"50%_\\\")", R + ".StartsWith(N, V(\\\"50%_\\\"))")]
    [Arguments(
        "upper(coalesce(o.Notes, \\\"x\\\")) == \\\"X\\\"",
        F + ".Upper(" + F + ".Coalesce(N, \\\"x\\\")).Eq(\\\"X\\\")"
    )]
    public async Task EachFunctionIsACriteriaCall(string condition, string call)
    {
        var expected = call.Replace("N,", Orders + ".Notes,")
            .Replace("(N)", $"({Orders}.Notes)")
            .Replace("V(", Value + "(")
            .Replace("\\\"", "\"");

        await Assert.That(WhereOf(condition, "string p")).IsEqualTo($".Where({expected})");
    }

    [Test]
    public async Task LengthIsComparedAsANumber()
    {
        await Assert
            .That(WhereOf("length(o.Notes) > limit", "int limit"))
            .IsEqualTo($".Where({F}.Length({Orders}.Notes).Gt(@limit))");

        await Assert
            .That(WhereOf("3 < length(o.Notes)", ""))
            .IsEqualTo($".Where({F}.Length({Orders}.Notes).Gt(3))");
    }

    [Test]
    [Arguments(
        "ext.unaccent(o.Notes) == p",
        F + ".SqlFunction<global::Shop.Order, string>(\"ext.unaccent\", N).Eq(@p)"
    )]
    [Arguments(
        "@public.similar(o.Notes, p)",
        R + ".IsTrue(" + F + ".SqlFunction<global::Shop.Order, bool>(\"public.similar\", N, V(@p)))"
    )]
    [Arguments(
        "widen(o.Priority, 2) > limit",
        F
            + ".SqlFunction<global::Shop.Order, long>(\"widen\", P, "
            + F
            + ".Value<global::Shop.Order, long>(2)).Gt(@limit)"
    )]
    public async Task ADeclaredAndASchemaQualifiedName(string condition, string call)
    {
        var expected = call.Replace("N)", $"{Orders}.Notes)")
            .Replace("N,", $"{Orders}.Notes,")
            .Replace("P,", $"{Orders}.Priority,")
            .Replace("V(", Value + "(");

        await Assert
            .That(WhereOf(condition, "string p, long limit", Declarations))
            .IsEqualTo($".Where({expected})");
    }

    [Test]
    public async Task AParenthesizedCoalescingIsAReceiver()
    {
        var where = WhereOf("(o.Notes ?? p).Contains(p)", "string p");

        await Assert.That(where).Contains("Restrictions.Contains(");
        await Assert.That(where).Contains("Functions.Coalesce(");
    }

    [Test]
    [Arguments("(o.Notes).ToLower() == p", "o.Notes.ToLower() == p")]
    [Arguments("((o.Notes)).ToUpper() == p", "o.Notes.ToUpper() == p")]
    [Arguments("(o.Notes).StartsWith(p)", "o.Notes.StartsWith(p)")]
    [Arguments("(o.Notes).Contains(p)", "o.Notes.Contains(p)")]
    [Arguments("((o.Notes ?? p)).EndsWith(p)", "(o.Notes ?? p).EndsWith(p)")]
    [Arguments("(o.Notes.ToLower()).StartsWith(p)", "o.Notes.ToLower().StartsWith(p)")]
    public async Task AReceiverInParenthesesIsTheReceiver(string written, string plain)
    {
        await Assert.That(WhereOf(written, "string p")).IsEqualTo(WhereOf(plain, "string p"));
    }

    [Test]
    [Arguments("!o.Notes.StartsWith(p)")]
    [Arguments("lower(o.Notes) != p")]
    [Arguments("!like(o.Notes, p)")]
    public async Task AFunctionOfANullableMemberIsWarnedAsAComparisonIs(string condition)
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find(string p);"
            )
        );

        await Assert.That(diagnostics.Select(found => found.Id)).Contains("TORP0230");
    }

    /// <summary>A null does not go through coalesce, and nothing is known of a declared function.</summary>
    [Test]
    [Arguments("coalesce(o.Notes, p) != p")]
    [Arguments("ext.unaccent(o.Notes) != p")]
    public async Task WhatANullMayNotGoThroughIsNotWarned(string condition)
    {
        var diagnostics = ContextHarness.Reported(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find({NamedBy(condition, "string p")});"
            ),
            ContextSources.PersistenceFile(Declarations)
        );

        await Assert.That(diagnostics.Select(found => found.Id)).DoesNotContain("TORP0230");
    }

    /// <summary>C# converts an <c>int</c> constant that fits to a smaller parameter.</summary>
    [Test]
    public async Task AWholeLiteralThatFitsASmallerParameterIsTaken()
    {
        var where = WhereOf("narrow(o.Notes, 2, 3, -4, 0x10) == 1", "", Declarations);

        await Assert.That(where).Contains("Value<global::Shop.Order, short>(2)");
        await Assert.That(where).Contains("Value<global::Shop.Order, uint>(0x10)");
    }

    private static string WhereOf(string condition, string parameters, string? declarations = null)
    {
        var sources = SourcesFor(condition, NamedBy(condition, parameters), declarations);
        var (run, output) = ContextHarness.Run([.. sources]);
        var source = ContextHarness.ContextSourceOf(run, "TradingSession");
        var errors = ContextHarness.ErrorsOf(output);

        var refusals = run.Diagnostics.Where(found =>
            found.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error
        );

        if (errors.Length > 0 || refusals.Any())
        {
            throw new InvalidOperationException(
                $"{string.Join("\n", refusals)}\n{errors}\n{source}"
            );
        }

        var body = ContextHarness.ImplementationOf(source, "Find");
        var start = body.IndexOf(".Where(", StringComparison.Ordinal);
        var end = body.IndexOf(".ListAsync(", StringComparison.Ordinal);

        return body[start..end];
    }

    /// <summary>Those of the parameters the condition names: another would be refused as unused.</summary>
    private static string NamedBy(string condition, string parameters) =>
        string.Join(
            ", ",
            parameters
                .Split(", ", StringSplitOptions.RemoveEmptyEntries)
                .Where(parameter =>
                    Regex.IsMatch(condition, $@"(?<![.\w]){parameter.Split(' ')[1]}\b")
                )
        );

    private static System.Collections.Generic.List<string> SourcesFor(
        string condition,
        string parameters,
        string? declarations
    )
    {
        var sources = new System.Collections.Generic.List<string>
        {
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find({parameters});"
            ),
        };

        if (declarations is not null)
        {
            sources.Add(ContextSources.PersistenceFile(declarations));
        }

        return sources;
    }
}
