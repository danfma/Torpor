using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// <c>select</c> of a member or a <c>new</c> in <c>[Query]</c> (ADR-0041, Decision 6): the calls it
/// generates, and what criteria cannot check, which the build does (TORP0290 to TORP0292).
/// </summary>
public sealed class TextQuerySelectionTests
{
    private const string Criteria = "global::Torpor.Sessions.Queries.Criteria.";
    private const string Columns = "global::Shop.Persistence.OrderColumns";

    private const string Dtos = """
        #nullable enable
        namespace Shop;

        public sealed record Summary(Shop.OrderNumber Number, int Priority, string? Notes, decimal Total = 0m);

        public sealed class Sheet
        {
            public int Priority { get; set; }

            public required long Quantity { get; init; }
        }

        public sealed record Narrow(string Notes);

        public sealed record Ranked(int Priority);
        """;

    [Test]
    public async Task AMemberIsSelectedByItsColumnAsNullableAsTheReturnType()
    {
        var list = Implementation(
            "from o in Orders select o.Priority",
            "public partial ValueTask<IList<int>> Find();"
        );

        await Assert
            .That(list)
            .Contains($".SetProjection({Criteria}Projections.Property({Columns}.Priority))");

        await Assert.That(list).Contains(".ListAsync()");

        var optional = Implementation(
            "from o in Orders select o.Notes",
            "public partial ValueTask<string?> Find();"
        );

        await Assert.That(optional).Contains($"{Criteria}NullableReferenceProjections.OrNull(");
        await Assert.That(optional).DoesNotContain("??");
    }

    [Test]
    public async Task ExactlyOneValueThrowsForNoRowNamingTheMethod()
    {
        var single = Implementation(
            "from o in Orders select o.Priority",
            "public partial ValueTask<int> Find();"
        );

        await Assert.That(single).DoesNotContain("OrNull");
        await Assert.That(single).Contains("switch");
        await Assert.That(single).Contains("OrderRepository.Find found no row");
        await Assert.That(single).Contains("NonUniqueResultException");
        await Assert.That(single).Contains(".Take(2).SetProjection(");

        var text = Implementation(
            "from o in Orders select o.Number",
            "public partial ValueTask<OrderNumber> Find();"
        );

        await Assert.That(text).DoesNotContain("OrNull");
        await Assert.That(text).Contains("OrderRepository.Find found no row");
    }

    [Test]
    public async Task LongAndBoolAreTheSelectedValueNotACountOrAnExists()
    {
        var value = Implementation(
            "from o in Orders select o.Quantity",
            "public partial ValueTask<long> Find();"
        );

        await Assert.That(value).Contains($"Projections.Property({Columns}.Quantity)");
        await Assert.That(value).DoesNotContain("CountAsync");

        // Selected as a 'bool', a column is its value too: the type is judged, not an exists test.
        var mismatch = Refusal(
            "[Query(\"from o in Orders select o.Quantity\")] public partial ValueTask<bool> Find();"
        );

        await Assert.That(mismatch.Id).IsEqualTo("TORP0291");

        var count = Implementation(
            "from o in Orders select o",
            "public partial ValueTask<long> Find();"
        );

        await Assert.That(count).Contains("CountAsync");
    }

    [Test]
    public async Task AConstructorTakesItsColumnsByPosition()
    {
        var implementation = Implementation(
            "from o in Orders select new Summary(o.Number, o.Priority, o.Notes, o.Total.Amount)",
            "public partial ValueTask<IList<Summary>> Find();"
        );

        await Assert
            .That(implementation)
            .Contains($".Add({Criteria}Projections.Property({Columns}.Number), \"Number\")");

        await Assert
            .That(implementation)
            .Contains($".Add({Criteria}Projections.Property({Columns}.TotalAmount), \"Total\")");

        await Assert
            .That(implementation)
            .Contains("ResultTransformer<global::Shop.Summary>.Generated<SummaryProjection_");
    }

    [Test]
    public async Task AnInitializerNamesTheMemberEachColumnFills()
    {
        var implementation = Implementation(
            "from o in Orders select new Sheet { Quantity = o.Quantity }",
            "public partial ValueTask<Sheet?> Find();"
        );

        await Assert
            .That(implementation)
            .Contains($".Add({Criteria}Projections.Property({Columns}.Quantity), \"Quantity\")");

        await Assert.That(implementation).Contains(".UniqueResultAsync()");
    }

    [Test]
    [Arguments("o.Notes", "public partial ValueTask<string> Find();", "TORP0290", "o.Notes")]
    [Arguments("o.Notes", "public partial ValueTask<IList<string>> Find();", "TORP0290", "o.Notes")]
    [Arguments(
        "new Narrow(o.Notes)",
        "public partial ValueTask<IList<Narrow>> Find();",
        "TORP0290",
        "o.Notes"
    )]
    [Arguments("o.Priority", "public partial ValueTask<long> Find();", "TORP0291", "o.Priority")]
    [Arguments(
        "new Summary(o.Number, o.Quantity, o.Notes)",
        "public partial ValueTask<IList<Summary>> Find();",
        "TORP0291",
        "o.Quantity"
    )]
    [Arguments(
        "new Narrow(o.Notes)",
        "public partial ValueTask<IList<Summary>> Find();",
        "TORP0292",
        "Narrow"
    )]
    [Arguments(
        "new Summary(o.Number)",
        "public partial ValueTask<IList<Summary>> Find();",
        "TORP0292",
        "new Summary(o.Number)"
    )]
    [Arguments(
        "new Narrow(o.Notes, o.Notes)",
        "public partial ValueTask<IList<Narrow>> Find();",
        "TORP0292",
        "new Narrow(o.Notes, o.Notes)"
    )]
    [Arguments(
        "new Sheet { Priority = o.Priority }",
        "public partial ValueTask<IList<Sheet>> Find();",
        "TORP0292",
        "new Sheet { Priority = o.Priority }"
    )]
    [Arguments(
        "new Sheet { Quantity = o.Quantity, Other = o.Priority }",
        "public partial ValueTask<IList<Sheet>> Find();",
        "TORP0292",
        "Other"
    )]
    [Arguments(
        "new Sheet { Quantity = o.Quantity, Quantity = o.Quantity }",
        "public partial ValueTask<IList<Sheet>> Find();",
        "TORP0292",
        "Quantity"
    )]
    [Arguments(
        "new Order()",
        "public partial ValueTask<IList<Order>> Find();",
        "TORP0092",
        "new Order()"
    )]
    [Arguments(
        "new Customer { Name = o.Notes }",
        "public partial ValueTask<IList<Customer>> Find();",
        "TORP0292",
        "Customer"
    )]
    [Arguments(
        "new Customer { Name = o.Notes }",
        "public partial ValueTask<IList<Customer?>> Find();",
        "TORP0078",
        ""
    )]
    [Arguments("o.Priority", "public partial ValueTask<IList<int>?> Find();", "TORP0078", "")]
    [Arguments("o.Priority", "public partial ValueTask Find();", "TORP0078", "")]
    [Arguments(
        "o.Total",
        "public partial ValueTask<IList<decimal>> Find();",
        "TORP0082",
        "o.Total"
    )]
    public async Task ASelectThatDoesNotFitIsRefused(
        string selected,
        string declaration,
        string id,
        string located
    )
    {
        var members = $"[Query(\"from o in Orders select {selected}\")] {declaration}";
        var diagnostic = Refusal(members);

        await Assert.That(diagnostic.Id).IsEqualTo(id);

        if (located.Length > 0)
        {
            await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo(located);
        }
    }

    [Test]
    public async Task ASelectWithAnAssociationParameterIsTorp0077()
    {
        var diagnostic = Refusal(
            "[Query(\"from o in Orders select o.Priority\")] public partial ValueTask<IList<int>> Find(Torpor.Sessions.Associations.Association<Order> lines);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains("'select'");
    }

    [Test]
    public async Task APageIsAppliedBeforeTheProjection()
    {
        var page = Implementation(
            "from o in Orders orderby o.Priority select o.Priority",
            "public partial ValueTask<IList<int>> Find(Torpor.Sessions.Queries.Page page);"
        );

        await Assert.That(page).Contains(".Skip(@page.Skip).Take(@page.Take).SetProjection(");
    }

    /// <summary>After a <c>select</c>, <c>long</c> and <c>bool</c> are one value and no count.</summary>
    [Test]
    [Arguments("o.Quantity", "ValueTask<long>")]
    [Arguments("o.Priority", "ValueTask<int>")]
    [Arguments("o.Notes", "ValueTask<string?>")]
    [Arguments("o.Quantity", "ValueTask<bool>")]
    public async Task APageForOneValueIsRefusedAsOneValueNotAsACount(string select, string returns)
    {
        // A 'bool' of another column is refused for its type too.
        var finding = TextQueryLocations
            .Reported(
                $"[Query(\"from o in Orders select {select}\")] public partial {returns} Find(Torpor.Sessions.Queries.Page page);",
                Dtos
            )
            .Single(reported => reported.Id == "TORP0077");

        var message = finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert.That(finding.Id).IsEqualTo("TORP0077");
        await Assert.That(message).Contains("returns one value has no page");
        await Assert.That(message).Contains("ValueTask<IList<");
    }

    [Test]
    public async Task AFunctionInTheWhereIsAppliedBesideASelect()
    {
        var found = Implementation(
            "from o in Orders where o.Notes.ToLower() == notes select o.Priority",
            "public partial ValueTask<IList<int>> Find(string notes);"
        );

        await Assert.That(found).Contains($".Where({Criteria}Functions.Lower(");
        await Assert.That(found).Contains($".SetProjection({Criteria}Projections.Property(");
    }

    [Test]
    [Arguments("lower(o.Notes)")]
    [Arguments("o.Notes.ToUpper()")]
    [Arguments("new Narrow(o.Notes.ToUpper())")]
    [Arguments("new Narrow(Notes: upper(o.Notes))")]
    [Arguments("new Narrow(upper(o.Notes))")]
    [Arguments("new Sheet { Priority = length(o.Notes) }")]
    public async Task AFunctionInTheSelectIsRefusedNamingTheWayOut(string select)
    {
        var finding = Refusal(
            $"[Query(\"from o in Orders select {select}\")] public partial ValueTask<IList<string>> Find();"
        );

        var message = finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert.That(finding.Id).IsEqualTo("TORP0092");

        await Assert
            .That(message)
            .Contains(
                "select the column and apply the function to the result in C#, or write the statement in [Sql]"
            );
    }

    /// <summary>
    /// A projection takes a column: a function in a criteria projection does not compile
    /// (ADR-0041, "Not projectable").
    /// </summary>
    [Test]
    public async Task ACriteriaProjectionDoesNotTakeAFunction()
    {
        var (_, output) = ContextHarness.RunOrderRepository(
            "",
            $$"""
            namespace Shop;

            internal static class Probe
            {
                public static object Lowered() =>
                    {{Criteria}}Projections.Property(
                        {{Criteria}}Functions.Lower({{Columns}}.Notes)
                    );
            }
            """
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).Contains("CS0411");
    }

    /// <summary>The row the generated body reads never takes the name of a parameter.</summary>
    [Test]
    public async Task OneValueCompilesBesideParametersNamedAsItsRow()
    {
        var found = Implementation(
            "from o in Orders where o.Priority == __row && o.Priority != __row1 select o.Priority",
            "public partial ValueTask<int> Find(int __row, int __row1);"
        );

        await Assert.That(found).Contains("[var ___row] => ___row,");
    }

    /// <summary>A collection is read into a local of its own, which the row must not take.</summary>
    [Test]
    [Arguments("row")]
    [Arguments("__row")]
    public async Task OneValueCompilesBesideACollectionNamedAsItsRow(string name)
    {
        var found = Implementation(
            $"from o in Orders where {name}.Contains(o.Priority) select o.Priority",
            $"public partial ValueTask<int> Find(System.Collections.Generic.List<int> {name});"
        );

        await Assert.That(found).Contains("OrderRepository.Find found no row");
    }

    [Test]
    public async Task ARefusedTextWithAnAssociationIsNotTakenForACount()
    {
        var reported = TextQueryLocations.Reported(
            "[Query(\"from o in Orders select o.Priority + 1\")] public partial ValueTask<long> Find(Torpor.Sessions.Associations.Association<Order> lines);",
            Dtos
        );

        await Assert.That(reported.Single().Id).IsEqualTo("TORP0092");
    }

    /// <summary>What a page's declaration breaks does not depend on reading the text.</summary>
    [Test]
    public async Task ARefusedTextStillReportsTwoPages()
    {
        var reported = TextQueryLocations.Reported(
            "[Query(\"from o in Orders select o.Priority + 1\")] public partial ValueTask<IList<int>> Find(Torpor.Sessions.Queries.Page first, Torpor.Sessions.Queries.Page second);",
            Dtos
        );

        await Assert.That(reported.Select(finding => finding.Id)).Contains("TORP0077");
    }

    /// <summary>A position takes a member alone, and the refusal says what else was written.</summary>
    [Test]
    [Arguments("Number: o.Number", "Number: o.Number")]
    [Arguments("ref o.Number", "ref o.Number")]
    public async Task ANamedOrRefArgumentIsRefusedForWhatItIs(string arguments, string written)
    {
        var finding = Refusal(
            $"[Query(\"from o in Orders select new Narrow({arguments})\")] public partial ValueTask<IList<Narrow>> Find();"
        );

        var message = finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert.That(finding.Id).IsEqualTo("TORP0092");
        await Assert.That(message).Contains($"the argument '{written}'");
        await Assert.That(message).Contains("pass the member by position");
    }

    [Test]
    [Arguments("(o.Priority)", "int")]
    [Arguments("new Ranked((o.Priority))", "Ranked")]
    [Arguments("new Sheet { Priority = (o.Priority), Quantity = (o.Quantity) }", "Sheet")]
    public async Task AMemberInParenthesesIsTheMemberInEveryForm(string select, string row)
    {
        var found = Implementation(
            $"from o in Orders select {select}",
            $"public partial ValueTask<IList<{row}>> Find();"
        );

        await Assert.That(found).Contains($"Projections.Property({Columns}.Priority)");
    }

    [Test]
    public async Task ACompoundAssignmentInAnInitializerIsRefused()
    {
        var finding = Refusal(
            "[Query(\"from o in Orders select new Sheet { Quantity = o.Quantity, Priority += o.Priority }\")] public partial ValueTask<IList<Sheet>> Find();"
        );

        await Assert.That(finding.Id).IsEqualTo("TORP0092");
    }

    /// <summary>Type arguments are not compared, every name is: a sibling class is another class.</summary>
    [Test]
    public async Task ANewOfAnotherClassNestedInAGenericOneIsRefused()
    {
        var finding = TextQueryLocations
            .Reported(
                "[Query(\"from o in Orders select new Outer<int>.Other(o.Priority)\")] public partial ValueTask<IList<Outer<int>.Inner>> Find();",
                "#nullable enable\nnamespace Shop;\npublic static class Outer<T>\n{\n    public sealed record Inner(int Priority);\n\n    public sealed record Other(int Priority);\n}"
            )
            .Single();

        await Assert.That(finding.Id).IsEqualTo("TORP0292");
    }

    /// <summary>A text that was not read may have selected a value, so no rule judges its page.</summary>
    [Test]
    public async Task ARefusedTextWithAPageSaysNothingOfThePage()
    {
        var reported = TextQueryLocations.Reported(
            "[Query(\"from o in Orders select o.Priority + 1\")] public partial ValueTask<int> Find(Torpor.Sessions.Queries.Page page);",
            Dtos
        );

        await Assert.That(reported.Single().Id).IsEqualTo("TORP0092");
    }

    private static string Implementation(string query, string declaration)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            $"[Query(\"{query}\")] {declaration}",
            Dtos
        );

        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length > 0
            ? throw new System.InvalidOperationException($"{errors}\n{source}")
            : ContextHarness.ImplementationOf(source, "Find");
    }

    private static Diagnostic Refusal(string members)
    {
        var (source, output) = ContextHarness.RunOrderRepository(members, Dtos);
        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length > 0
            ? throw new System.InvalidOperationException($"{errors}\n{source}")
            : TextQueryLocations.Reported(members, Dtos).Single();
    }

    [Test]
    [Arguments("new Extra(o.Priority) { Note = o.Notes }", "TORP0092", "")]
    [Arguments(
        "new Extra(o.Priority)",
        "TORP0292",
        "cannot fill Note besides the constructor, so write criteria with a projection list"
    )]
    [Arguments(
        "new Extra { Priority = o.Priority }",
        "TORP0292",
        "cannot fill Note besides the constructor, so write criteria with a projection list"
    )]
    [Arguments("new Extra { Missing = o.Priority }", "TORP0292", "has no property 'Missing'")]
    [Arguments("new Extra { Note = o.Notes, Note = o.Notes }", "TORP0292", "set twice")]
    public async Task ARefusedNewReportsOneFindingThatSaysWhy(
        string select,
        string id,
        string message
    )
    {
        var finding = TextQueryLocations
            .Reported(
                $"[Query(\"from o in Orders select {select}\")] public partial ValueTask<IList<Extra>> Find();",
                "#nullable enable\nnamespace Shop;\npublic sealed record Extra(int Priority) { public string? Note { get; init; } }"
            )
            .Single();

        await Assert.That(finding.Id).IsEqualTo(id);

        await Assert
            .That(finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains(message);
    }

    [Test]
    public async Task ANewMayNameItsClassFromTheGlobalNamespace()
    {
        var reported = TextQueryLocations.Reported(
            "[Query(\"from o in Orders select new global::Shop.Page(o.Priority)\")] public partial ValueTask<IList<Page>> Find();",
            "#nullable enable\nnamespace Shop;\npublic sealed record Page(int Priority);"
        );

        await Assert.That(reported).IsEmpty();
    }
}
