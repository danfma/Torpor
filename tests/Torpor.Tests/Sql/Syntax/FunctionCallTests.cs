using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>The function-call node and the PostgreSQL text of each built-in (ADR-0023, Decision 9).</summary>
public sealed class FunctionCallTests
{
    private static readonly SqlExpression Name = ColumnReference.Named("name");

    private static readonly SqlExpression First = ParameterReference.At(0);

    [Test]
    [Arguments(FunctionCall.Lower, "lower(\"name\")")]
    [Arguments(FunctionCall.Upper, "upper(\"name\")")]
    [Arguments(FunctionCall.Trim, "trim(\"name\")")]
    [Arguments(FunctionCall.Length, "length(\"name\")")]
    public async Task AFunctionOfOneArgument(string function, string expected)
    {
        await Assert.That(Text(FunctionCall.BuiltIn(function, Name))).IsEqualTo(expected);
    }

    /// <summary>Each argument is written once, so the parameters stay in the order they are bound.</summary>
    [Test]
    [Arguments(FunctionCall.Coalesce, "coalesce(\"name\", $1)")]
    [Arguments(FunctionCall.StartsWith, "starts_with(\"name\", $1)")]
    [Arguments(FunctionCall.EndsWith, "starts_with(reverse(\"name\"), reverse($1))")]
    [Arguments(FunctionCall.Contains, "strpos(\"name\", $1) > 0")]
    public async Task AFunctionOfTwoArguments(string function, string expected)
    {
        await Assert.That(Text(FunctionCall.BuiltIn(function, Name, First))).IsEqualTo(expected);
    }

    [Test]
    public async Task CallsNest()
    {
        var call = FunctionCall.BuiltIn(
            FunctionCall.Length,
            FunctionCall.BuiltIn(FunctionCall.Lower, FunctionCall.BuiltIn(FunctionCall.Trim, Name))
        );

        await Assert.That(Text(call)).IsEqualTo("length(lower(trim(\"name\")))");
    }

    [Test]
    public async Task ACallIsParenthesizedAsAnOperandOfAComparison()
    {
        var comparison = Equality.Of(FunctionCall.BuiltIn(FunctionCall.Lower, Name), First);

        await Assert.That(Text(comparison)).IsEqualTo("(lower(\"name\")) = $1");
    }

    [Test]
    [Arguments("unaccent", "unaccent(\"name\")")]
    [Arguments("ext.unaccent", "ext.unaccent(\"name\")")]
    [Arguments("date_trunc", "date_trunc(\"name\")")]
    public async Task ADeclaredFunctionIsWrittenByItsName(string function, string expected)
    {
        await Assert.That(Text(FunctionCall.Declared(function, Name))).IsEqualTo(expected);
    }

    [Test]
    public async Task ADeclaredFunctionMayTakeNothing()
    {
        await Assert.That(Text(FunctionCall.Declared("now"))).IsEqualTo("now()");
    }

    /// <summary>The name is written into the text as it is, so nothing but a name is accepted.</summary>
    [Test]
    [Arguments("")]
    [Arguments("1x")]
    [Arguments("a b")]
    [Arguments("a.b.c")]
    [Arguments("a.")]
    [Arguments("x(); DROP TABLE t; --")]
    [Arguments("\"quoted\"")]
    public async Task ANameThatIsNoNameIsRefused(string function)
    {
        await Assert.That(() => FunctionCall.Declared(function)).Throws<ArgumentException>();
    }

    [Test]
    public async Task ABuiltInTakesItsOwnNumberOfArguments()
    {
        await Assert
            .That(() => FunctionCall.BuiltIn(FunctionCall.Coalesce, Name))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task ABuiltInTheDialectCannotRenderIsRefusedByBothNames()
    {
        await Assert
            .That(() => Text(FunctionCall.BuiltIn("soundex", Name)))
            .Throws<NotSupportedException>()
            .WithMessage("PostgreSqlDialect has no rendering for the built-in function 'soundex'.");
    }

    [Test]
    public async Task TheArgumentsAreCopied()
    {
        var arguments = new[] { Name };
        var call = FunctionCall.BuiltIn(FunctionCall.Lower, arguments);

        arguments[0] = First;

        await Assert.That(Text(call)).IsEqualTo("lower(\"name\")");
    }

    private static string Text(SqlExpression expression)
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        expression.Accept(writer);

        return writer.ToString();
    }
}
