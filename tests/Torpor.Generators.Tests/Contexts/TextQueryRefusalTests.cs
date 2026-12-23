using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>What <c>[Query]</c> refuses, each saying what to write instead (ADR-0023, Decision 8).</summary>
public sealed class TextQueryRefusalTests
{
    private const string Supported =
        "; [Query] supports 'from', 'where', 'orderby' and 'select' (the range variable, a member or 'new' of members), comparisons (==, !=, <, <=, >, >=) of a member or a function with a parameter, an enum constant or a literal of its own type, '== null' and '!= null', &&, ||, ! and parentheses, values.Contains(o.Member), ToLower, ToUpper, StartsWith, EndsWith, Contains and ?? on a string member, and the functions lower, upper, trim, length, coalesce, starts_with, like and those [SqlFunction] declares; use [Sql] for anything else";

    private const string Rows = "public partial ValueTask<IList<Order>> Find";

    [Test]
    [Arguments(
        "from o in Orders join c in Customers on o.CustomerId equals c.Id select o",
        "join",
        "'join' is not supported yet; write the join in [Sql]"
    )]
    [Arguments(
        "from o in Orders let p = o.Priority select o",
        "let",
        "'let' is not supported yet; repeat the expression where it is used"
    )]
    [Arguments(
        "from o in Orders from c in Customers select o",
        "from",
        "a second 'from' is not supported yet; write the join in [Sql]"
    )]
    [Arguments(
        "from o in Orders orderby o.Id orderby o.Priority select o",
        "orderby",
        "a second 'orderby' is not supported yet; write one 'orderby' with its keys separated by commas"
    )]
    [Arguments(
        "from o in Orders group o by o.Status",
        "group",
        "'group' is not supported yet; write 'select o'"
    )]
    [Arguments(
        "from o in Orders select o into g select g",
        "into",
        "'into' is not supported yet; end the query at 'select o'"
    )]
    [Arguments(
        "from o in Orders select o.Priority + 1",
        "o.Priority + 1",
        "the projection 'o.Priority + 1' is not supported yet; write 'select o', 'select o.Member' or 'select new T(...)' of members"
    )]
    [Arguments(
        "from Order o in Orders select o",
        "Order",
        "a typed range variable is not supported yet; write 'from o in Orders'"
    )]
    [Arguments(
        "from o in Orders where o.Priority == p == true select o",
        "==",
        "'==' is not supported yet; a comparison is no operand of another; join conditions with '&&', '||' or '!'"
    )]
    [Arguments(
        "from o in Orders where o.Notes.Trim() == null select o",
        "Trim",
        "'o.Notes.Trim()' is not supported yet; write 'trim(o.Notes)', which removes only spaces, while C# Trim() also removes tabs, line breaks and other white space, and which takes no column with a converter"
    )]
    [Arguments(
        "from o in Orders where (o.Notes!).Trim() == null select o",
        "Trim",
        "'(o.Notes!).Trim()' is not supported yet; write 'trim(o.Notes)', which removes only spaces, while C# Trim() also removes tabs, line breaks and other white space, and which takes no column with a converter"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToLower().Trim() == null select o",
        "Trim",
        "'o.Notes!.ToLower().Trim()' is not supported yet; write 'trim(o.Notes.ToLower())', which removes only spaces, while C# Trim() also removes tabs, line breaks and other white space, and which takes no column with a converter"
    )]
    [Arguments(
        "from o in Orders where o.Notes.Contains(prefix, comparison) select o",
        "Contains",
        "'o.Notes.Contains(prefix, comparison)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes.Equals(prefix, comparison) select o",
        "Equals",
        "'o.Notes.Equals(prefix, comparison)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where Enumerable.Contains(ids, o.Id) select o",
        "Contains",
        "'Enumerable.Contains(ids, o.Id)' is not supported yet; write 'values.Contains(o.Member)', where 'values' is a parameter"
    )]
    [Arguments(
        "from o in Orders where o.Notes == prefix.Trim() select o",
        "Trim",
        "'prefix.Trim()' is not supported yet; compute the value before the call and pass it as a parameter"
    )]
    [Arguments(
        "from o in Orders where o.Notes.Equals(o) select o",
        "Equals",
        "'o.Notes.Equals(o)' is not supported yet; write '=='"
    )]
    [Arguments(
        "from o in Orders where o.Priority + 1 == null select o",
        "+",
        "'+' is not supported yet; compute the value before the call and pass it as a parameter"
    )]
    [Arguments(
        "from o in Orders where o.Notes == null & o.Notes == null select o",
        "&",
        "'&' is not supported yet; write '&&'"
    )]
    [Arguments(
        "from o in Orders where o.Notes == null | o.Notes == null select o",
        "|",
        "'|' is not supported yet; write '||'"
    )]
    [Arguments(
        "from o in Orders where o.Notes = null select o",
        "=",
        "'=' is not supported yet; write '==' to compare"
    )]
    [Arguments(
        "from o in Orders where o.Notes is null select o",
        "is",
        "'is' is not supported yet; write '== null' or '!= null', and '==' for a value"
    )]
    [Arguments(
        "from o in Orders where o.Priority == 'c' select o",
        "'c'",
        "the literal ''c'' is not supported yet; pass it as a parameter of the method"
    )]
    [Arguments(
        "from o in Orders where o.Total.Amount > 100 select o",
        "100",
        "the int literal '100' compared with 'o.Total.Amount' of type 'decimal' is not supported yet; write '100m'"
    )]
    [Arguments(
        "from o in Orders where 1.5 < o.Total.Amount select o",
        "1.5",
        "the double literal '1.5' compared with 'o.Total.Amount' of type 'decimal' is not supported yet; write '1.5m'"
    )]
    [Arguments(
        "from o in Orders where o.Quantity == -1 select o",
        "-1",
        "the int literal '-1' compared with 'o.Quantity' of type 'long' is not supported yet; write '-1L'"
    )]
    [Arguments(
        "from o in Orders where o.Priority == 1L select o",
        "1L",
        "the long literal '1L' compared with 'o.Priority' of type 'int' is not supported yet; pass it as a parameter of type 'int'"
    )]
    [Arguments(
        "from o in Orders where o.Number == null || o.Number == \\\"A-1\\\" select o",
        "\\\"A-1\\\"",
        "the string literal '\"A-1\"' compared with 'o.Number' of type 'Shop.OrderNumber' is not supported yet; pass it as a parameter of type 'Shop.OrderNumber'"
    )]
    [Arguments(
        "from o in Orders where o.Status == \\\"Placed\\\" select o",
        "\\\"Placed\\\"",
        "the string literal '\"Placed\"' compared with 'o.Status' of type 'Shop.OrderStatus' is not supported yet; write a constant of the enum, such as 'OrderStatus.Draft'"
    )]
    [Arguments(
        "from o in Orders where o.Priority + 1 == 2 select o",
        "+",
        "'+' is not supported yet; compute the value before the call and pass it as a parameter"
    )]
    [Arguments(
        "from o in Orders where o.Notes?.Length == null select o",
        "?",
        "'?.' is not supported yet; write '.' to reach a component's field, since SQL already reads null through; test anything else in [Sql]"
    )]
    [Arguments(
        "from o in Orders where true select o",
        "true",
        "'true' as a condition is not supported yet; compare it, as in 'o.Member == value'"
    )]
    [Arguments(
        "from o in Orders where !false select o",
        "false",
        "'false' as a condition is not supported yet; compare it, as in 'o.Member == value'"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains(prefix) select o",
        "Contains",
        "'o.Notes!.Contains(prefix)' is not supported yet; write 'o.Notes.Contains(prefix)', which takes a 'string' column with no converter and 'string' values that are not nullable"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.StartsWith(prefix) select o",
        "StartsWith",
        "'o.Notes!.StartsWith(prefix)' is not supported yet; write 'o.Notes.StartsWith(prefix)', which takes a 'string' column with no converter and 'string' values that are not nullable"
    )]
    [Arguments(
        "from o in Orders where (o.Notes!).EndsWith(prefix!) select o",
        "EndsWith",
        "'(o.Notes!).EndsWith(prefix!)' is not supported yet; write '(o.Notes).EndsWith(prefix)', which takes a 'string' column with no converter and 'string' values that are not nullable"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToLower() == prefix select o",
        "ToLower",
        "'o.Notes!.ToLower()' is not supported yet; write 'o.Notes.ToLower()', which takes a 'string' column with no converter and 'string' values that are not nullable"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToUpper() == prefix select o",
        "ToUpper",
        "'o.Notes!.ToUpper()' is not supported yet; write 'o.Notes.ToUpper()', which takes a 'string' column with no converter and 'string' values that are not nullable"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains(prefix.Trim()) select o",
        "Contains",
        "'o.Notes!.Contains(prefix.Trim())' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains(Normalize(prefix)) select o",
        "Contains",
        "'o.Notes!.Contains(Normalize(prefix))' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains(prefix.Length) select o",
        "Contains",
        "'o.Notes!.Contains(prefix.Length)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders orderby o.Notes!.ToLower() select o",
        "ToLower",
        "'o.Notes!.ToLower()' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToLowerInvariant() == prefix select o",
        "ToLowerInvariant",
        "'o.Notes!.ToLowerInvariant()' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains<char>(prefix) select o",
        "Contains<char>",
        "'o.Notes!.Contains<char>(prefix)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToLower<char>().Contains(prefix) select o",
        "ToLower<char>",
        "'o.Notes!.ToLower<char>()' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.Contains(prefix) == true select o",
        "Contains",
        "'o.Notes!.Contains(prefix)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where false != (o.Notes!.StartsWith(prefix)) select o",
        "StartsWith",
        "'o.Notes!.StartsWith(prefix)' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes!.ToLower().Contains(prefix) == true select o",
        "ToLower",
        "'o.Notes!.ToLower()' is not supported yet; a call that reads the row is not translated; write the test in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes select o",
        "o.Notes",
        "'o.Notes' as a condition is not supported yet; compare it, as in 'o.Member == value'"
    )]
    [Arguments(
        "from o in Orders where !o.Notes select o",
        "o.Notes",
        "'o.Notes' as a condition is not supported yet; compare it, as in 'o.Member == value'"
    )]
    [Arguments(
        "from o in Orders where o == null select o",
        "o",
        "'o' by itself is not supported yet; compare one of its members, such as 'o.Id'"
    )]
    [Arguments(
        "from o in Orders where o.Priority == o.Priority select o",
        "o.Priority == o.Priority",
        "a comparison of two members is not supported yet; compare a member with a parameter"
    )]
    [Arguments(
        "from o in Orders where null == null select o",
        "null == null",
        "a comparison of no member is not supported yet; write a member of the range variable on one side"
    )]
    [Arguments(
        "from o in Orders where o.Notes < null select o",
        "o.Notes < null",
        "ordering against null is not supported yet; write '== null' or '!= null'"
    )]
    [Arguments(
        "from o in Orders orderby null select o",
        "null",
        "ordering by 'null' is not supported yet; order by a member of the entity, such as 'o.Id'"
    )]
    [Arguments(
        "from o in Orders where o.Lines == null select o",
        "o.Lines",
        "'o.Lines', which reads a collection, is not supported yet; fetch it through an Association parameter, or test its rows in [Sql]"
    )]
    [Arguments(
        "from o in Orders where o.Notes.Length == null select o",
        "o.Notes.Length",
        "'o.Notes.Length', which reads inside 'o.Notes', is not supported yet; write 'length(o.Notes)', which counts a character outside the Basic Multilingual Plane, such as an emoji, as one, while C# Length counts two"
    )]
    public async Task AnUnsupportedConstructIsTorp0092OnItsTokenAndSaysWhatToWrite(
        string query,
        string token,
        string message
    )
    {
        var (diagnostic, members) = Single($"[Query(\"{query}\")] {Rows}();");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .IsEqualTo($"Query: {message}{Supported}");

        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo(token);
    }

    [Test]
    [Arguments("o.Notes.Contains(prefix)")]
    [Arguments("o.Notes.StartsWith(prefix)")]
    [Arguments("(o.Notes).EndsWith(prefix)")]
    [Arguments("o.Notes.ToLower() == prefix")]
    [Arguments("o.Notes.ToUpper() == prefix")]
    [Arguments("o.Notes.ToLower().Contains(prefix) && o.Notes.EndsWith(\\\"a\\\")")]
    public async Task TheCallSuggestedWithoutForgivingCompiles(string condition)
    {
        var (run, output) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders where {condition} select o\")] {Rows}(string prefix);"
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    [Test]
    [Arguments("o.Status < s", "OrderStatus s")]
    [Arguments("s <= o.Status", "OrderStatus s")]
    [Arguments("o.Status > s", "OrderStatus s")]
    [Arguments("o.Status >= s", "OrderStatus s")]
    public async Task OrderingAnEnumIsTorp0092(string condition, string parameters)
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where {condition} select o\")] {Rows}({parameters});"
        );

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .IsEqualTo(
                $"Query: ordering the enum 'o.Status' is not supported yet; an enum stored as text would be compared by its text; test its values with '==' or 'Contains'{Supported}"
            );
    }

    [Test]
    public async Task ARangeVariableNamedLikeAParameterIsTorp0092()
    {
        var (diagnostic, members) = Single(
            $"[Query(\"from p in Orders where p.Priority == p select p\")] {Rows}(int p);"
        );

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .StartsWith(
                "Query: a range variable named like the parameter 'p' is not supported yet; C# refuses it too: rename one of them;"
            );

        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo("p");
    }

    [Test]
    [Arguments(
        "from o in Orders where o.Priority == p or o.Priority == p select o",
        "int p",
        "; write '||' instead of 'OR'"
    )]
    [Arguments("from o in Orders orderby o.Id desc select o", "", "; write 'descending'")]
    [Arguments("from o in Orders orderby o.Id asc select o", "", "; write 'ascending'")]
    [Arguments(
        "from o in Orders where o.Notes == 'Placed' select o",
        "",
        "; write a string argument with double quotes, \"day\", not 'day'"
    )]
    public async Task ASyntaxErrorCarriesRoslynsMessageAndTheSpellingToWrite(
        string query,
        string parameters,
        string hint
    )
    {
        var (diagnostic, _) = Single($"[Query(\"{query}\")] {Rows}({parameters});");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0089");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .StartsWith("Query: CS")
            .And.EndsWith(hint);
    }

    [Test]
    [Arguments(
        "from o in Order select o",
        "TORP0090",
        "Query: 'Order' is not a repository of 'TradingSession'; known: Orders, Customers; write 'from o in Orders'"
    )]
    [Arguments(
        "from o in Orders where o.Status == status select o",
        "TORP0091",
        "Query: 'status' is neither the range variable 'o' nor a parameter of 'Find'; write 'o.Status' for the member"
    )]
    [Arguments(
        "from o in Orders where o.Priority == Order.Max select o",
        "TORP0091",
        "Query: 'Order' is neither the range variable 'o' nor a parameter of 'Find'; pass 'Order.Max' as a parameter of the method"
    )]
    [Arguments(
        "from o in Orders where o.Notes == wanted select o",
        "TORP0091",
        "Query: 'wanted' is neither the range variable 'o' nor a parameter of 'Find'; add it to the method's parameters"
    )]
    [Arguments(
        "from o in Orders where o.Stat == null select o",
        "TORP0085",
        "Query: 'Order' has no mapped member 'Stat'; the members are: Id, Number, Status, Quantity, Weight, Priority, Notes, Total.Amount, Total.Currency, CustomerId"
    )]
    [Arguments(
        "from o in Orders where o.status == null select o",
        "TORP0085",
        "Query: 'Order' has no mapped member 'status'; the members are: Id, Number, Status, Quantity, Weight, Priority, Notes, Total.Amount, Total.Currency, CustomerId; write 'o.Status'"
    )]
    [Arguments(
        "from o in Orders where o.TotalAmount == null select o",
        "TORP0085",
        "Query: 'Order' has no mapped member 'TotalAmount'; the members are: Id, Number, Status, Quantity, Weight, Priority, Notes, Total.Amount, Total.Currency, CustomerId; write 'o.Total.Amount'"
    )]
    [Arguments(
        "from o in Orders where o.Customer.Id == null select o",
        "TORP0085",
        "Query: 'Order' has no mapped member 'Customer.Id'; the members are: Id, Number, Status, Quantity, Weight, Priority, Notes, Total.Amount, Total.Currency, CustomerId; write 'o.CustomerId'"
    )]
    [Arguments(
        "from o in Orders orderby o.Total select o",
        "TORP0082",
        "Query: 'Total' cannot be compared: it is a component; name one of its members: o.Total.Amount, o.Total.Currency"
    )]
    public async Task ANameThatMeansNothingSaysWhatDoes(string query, string id, string message)
    {
        var (diagnostic, _) = Single($"[Query(\"{query}\")] {Rows}();");

        await Assert.That(diagnostic.Id).IsEqualTo(id);
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).IsEqualTo(message);
    }

    [Test]
    [Arguments(
        "o.Priority == p",
        "string p",
        "'string', but 'Order.Priority' compares with 'int' or a numeric type C# converts to it implicitly"
    )]
    [Arguments(
        "o.Priority == p",
        "int? p",
        "'int?', but a nullable parameter cannot be compared, since '= NULL' is never true; make it non-nullable, or write 'o.Priority == null' for a null test"
    )]
    [Arguments(
        "p.Contains(o.Priority)",
        "long[] p",
        "'long[]', but 'Order.Priority' is tested with Contains on a non-nullable array or collection of 'int'"
    )]
    [Arguments(
        "p.Contains(o.Priority)",
        "int p",
        "'int', but 'Order.Priority' is tested with Contains on a non-nullable array or collection of 'int'"
    )]
    [Arguments(
        "p.Contains(o.Notes)",
        "string?[] p",
        "'string?[]', but 'Order.Notes' is tested with Contains on a non-nullable array or collection of 'string'"
    )]
    [Arguments(
        "p.Contains(o.Priority)",
        "List<int>? p",
        "'System.Collections.Generic.List<int>?', but 'Order.Priority' is tested with Contains on a non-nullable array or collection of 'int'"
    )]
    [Arguments(
        "o.Priority == p",
        "CancellationToken p",
        "'System.Threading.CancellationToken', but it controls the query and is not a value the query compares"
    )]
    public async Task AParameterThatDoesNotCompareIsTorp0081OnTheParameter(
        string condition,
        string parameter,
        string reason
    )
    {
        var (diagnostic, members) = Single(
            $"[Query(\"from o in Orders where {condition} select o\")] {Rows}({parameter});"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .IsEqualTo($"Parameter 'p' is {reason}");

        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo(parameter);
    }

    [Test]
    [Arguments("ids.Contains(out o.Id)")]
    [Arguments("ids.Contains(ref o.Id)")]
    [Arguments("ids.Contains(value: o.Id)")]
    public async Task ContainsTakesItsArgumentAlone(string condition)
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where {condition} select o\")] {Rows}(System.Guid[] ids);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains("write 'o.Id' alone");
    }

    [Test]
    [Arguments("NOT o.Priority == 1", "write '!' instead of 'NOT'")]
    [Arguments("o.Notes IS null", "write '== null' or '!= null'")]
    [Arguments("o.Notes LIKE o.Notes", "write 'like(member, pattern)'")]
    public async Task ASpellingOfSqlIsToldTheOneOfCSharp(string condition, string hint)
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where {condition} select o\")] {Rows}();"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0089");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains(hint);
    }

    /// <summary><c>??</c> binds looser than a comparison, which is what the text got wrong.</summary>
    [Test]
    public async Task ACoalescingWithoutParenthesesIsToldWhereTheyGo()
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where o.Notes ?? p == p select o\")] {Rows}(string p);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .Contains("write '(a ?? b) == value'");
    }

    [Test]
    public async Task AnArrayOfMoreThanOneDimensionIsNotACollectionContainsTakes()
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where p.Contains(o.Id) select o\")] {Rows}(System.Guid[,] p);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");
    }

    [Test]
    [Arguments("#if DEBUG\nwhere o.Notes == null\n#endif")]
    [Arguments("#region every one\n#endregion")]
    public async Task APreprocessorDirectiveIsTorp0089AndDropsNoFilterSilently(string directive)
    {
        var members =
            $"[Query(\"\"\"\n    from o in Orders\n    {directive.Replace("\n", "\n    ")}\n    select o\n    \"\"\")] {Rows}();";

        var (diagnostic, _) = Single(members);

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0089");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .IsEqualTo(
                "Query: a preprocessor directive is not part of a query, and one could drop a filter; remove it"
            );
    }

    [Test]
    public async Task AParameterTheQueryNeverNamesIsTorp0087()
    {
        var (diagnostic, members) = Single(
            $"[Query(\"from o in Orders select o\")] {Rows}(int colour);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0087");
        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo("int colour");
    }

    [Test]
    public async Task IdentifierAndParameterProblemsAccumulate()
    {
        var found = TextQueryLocations.Reported(
            $"[Query(\"from o in Orders where o.Priority == a && o.Priority == missing && o.Notes == b select o\")] {Rows}(string a, int b, int unused);"
        );

        await Assert
            .That(string.Join(" ", found.Select(diagnostic => diagnostic.Id).Order()))
            .IsEqualTo("TORP0081 TORP0081 TORP0087 TORP0091");
    }

    [Test]
    public async Task AnUnknownMemberStopsTheTranslationAndSaysNothingOfTheParametersNotReached()
    {
        var (diagnostic, _) = Single(
            $"[Query(\"from o in Orders where o.Nope == a && o.Priority == b select o\")] {Rows}(int a, int b);"
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0085");
    }

    [Test]
    [Arguments(
        "from c in Customers select c",
        "public partial ValueTask<bool> Find();",
        "'Find' reads 'Customers', but a query of 'OrderRepository' reads its own root; write 'from c in Orders', or declare it in 'CustomerRepository'",
        "Customers"
    )]
    [Arguments(
        "from c in Customers select c",
        "public partial ValueTask<IList<Customer>> Find();",
        "'Find' reads 'Customers', but a query of 'OrderRepository' reads its own root; write 'from c in Orders', or declare it in 'CustomerRepository'",
        "Customers"
    )]
    [Arguments(
        "from c in Customers select c",
        "public partial ValueTask<IList<Order>> Find();",
        "'Find' returns 'Order' rows, but its query reads 'Customer'",
        "ValueTask<IList<Order>>"
    )]
    [Arguments(
        "from o in Orders select o",
        "public partial ValueTask<IList<Customer>> Find();",
        "'Find' returns 'Customer' rows, but its query reads 'Order'",
        "ValueTask<IList<Customer>>"
    )]
    public async Task AnotherRootOrAnotherRowIsTorp0079(
        string query,
        string declaration,
        string message,
        string located
    )
    {
        var (diagnostic, members) = Single($"[Query(\"{query}\")] {declaration}");

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0079");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).IsEqualTo(message);
        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo(located);
    }

    [Test]
    [Arguments("public partial ValueTask Find();", "TORP0078")]
    [Arguments("public partial ValueTask<int> Find();", "TORP0078")]
    [Arguments("public partial ValueTask<IList<Order?>> Find();", "TORP0078")]
    [Arguments("#nullable disable\npublic partial ValueTask<Order> Find();", "TORP0078")]
    [Arguments("public partial ValueTask<long> Find<T>();", "TORP0077")]
    public async Task TheDeclarationAndReturnTypeRulesAreReportedForQueryToo(
        string declaration,
        string id
    )
    {
        var (diagnostic, _) = Single($"[Query(\"from o in Orders select o\")]\n{declaration}");

        await Assert.That(diagnostic.Id).IsEqualTo(id);
    }

    /// <summary>The one diagnostic of a method that is implemented with a body that throws, in an output that compiles.</summary>
    private static (Diagnostic Diagnostic, string Members) Single(string members)
    {
        var (source, output) = ContextHarness.RunOrderRepository(members);
        var errors = ContextHarness.ErrorsOf(output);

        if (errors.Length > 0)
        {
            throw new System.InvalidOperationException($"{errors}\n{source}");
        }

        return (TextQueryLocations.Reported(members).Single(), members);
    }
}
