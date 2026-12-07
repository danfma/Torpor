using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>
/// The syntax tree is public contract (ADR-0006, Decision 1): this list changes only with a break
/// marked <c>!</c>, and only Torpor creates node types.
/// </summary>
public sealed class PublicSyntaxContractTests
{
    private static readonly Type[] PublicTypes = typeof(ISqlDialect)
        .Assembly.GetExportedTypes()
        .Where(type => type.Namespace == "Torpor.Sql.Syntax")
        .OrderBy(type => type.Name, StringComparer.Ordinal)
        .ToArray();

    /// <summary>
    /// The public members of the syntax types and of <see cref="PostgreSqlDialect"/>, with their
    /// nullability and modifiers; a new or changed member is a break marked <c>!</c>.
    /// </summary>
    private static readonly string[] PublicMembers =
    [
        "Assignment.ColumnReference Column { get; }",
        "Assignment.SqlExpression Value { get; }",
        "Assignment.static Assignment Of(ColumnReference, SqlExpression)",
        "ColumnReference.String Name { get; }",
        "ColumnReference.override Void Accept(SqlTextWriter)",
        "ColumnReference.static ColumnReference Named(String)",
        "Conjunction.ReadOnlySpan<SqlExpression> Terms { get; }",
        "Conjunction.override Void Accept(SqlTextWriter)",
        "Conjunction.static Conjunction Of(ReadOnlySpan<SqlExpression>)",
        "DeleteStatement.SqlExpression Where { get; }",
        "DeleteStatement.String Table { get; }",
        "DeleteStatement.override Void Accept(SqlTextWriter)",
        "DeleteStatement.static DeleteStatement From(String, SqlExpression)",
        "Equality.SqlExpression Left { get; }",
        "Equality.SqlExpression Right { get; }",
        "Equality.override Void Accept(SqlTextWriter)",
        "Equality.static Equality Of(SqlExpression, SqlExpression)",
        "ISqlDialect.abstract String QuoteIdentifier(String)",
        "ISqlDialect.abstract Void Write(ColumnReference, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(Conjunction, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(DeleteStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(Equality, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(InsertStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(ParameterReference, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(SelectStatement, SqlTextWriter)",
        "ISqlDialect.abstract Void Write(UpdateStatement, SqlTextWriter)",
        "InsertStatement.ReadOnlySpan<ColumnReference> Columns { get; }",
        "InsertStatement.ReadOnlySpan<SqlExpression> Values { get; }",
        "InsertStatement.String Table { get; }",
        "InsertStatement.override Void Accept(SqlTextWriter)",
        "InsertStatement.static InsertStatement Into(String, ReadOnlySpan<ColumnReference>, ReadOnlySpan<SqlExpression>)",
        "ParameterReference.Int32 Index { get; }",
        "ParameterReference.override Void Accept(SqlTextWriter)",
        "ParameterReference.static ParameterReference At(Int32)",
        "PostgreSqlDialect.String QuoteIdentifier(String)",
        "PostgreSqlDialect.Void Write(ColumnReference, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(Conjunction, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(DeleteStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(Equality, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(InsertStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(ParameterReference, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(SelectStatement, SqlTextWriter)",
        "PostgreSqlDialect.Void Write(UpdateStatement, SqlTextWriter)",
        "PostgreSqlDialect.static PostgreSqlDialect Instance { get; }",
        "SelectStatement.ReadOnlySpan<ColumnReference> Columns { get; }",
        "SelectStatement.SqlExpression? Where { get; }",
        "SelectStatement.String Table { get; }",
        "SelectStatement.override Void Accept(SqlTextWriter)",
        "SelectStatement.static SelectStatement From(String, ReadOnlySpan<ColumnReference>, SqlExpression?)",
        "SqlExpression.abstract Void Accept(SqlTextWriter)",
        "SqlStatement.abstract Void Accept(SqlTextWriter)",
        "SqlTextWriter..ctor(ISqlDialect, PlaceholderStyle)",
        "SqlTextWriter.ISqlDialect Dialect { get; }",
        "SqlTextWriter.Void Write(Char)",
        "SqlTextWriter.Void Write(String)",
        "SqlTextWriter.Void WriteIdentifier(String)",
        "SqlTextWriter.Void WriteParameter(Int32)",
        "SqlTextWriter.override String ToString()",
        "UpdateStatement.ReadOnlySpan<Assignment> Assignments { get; }",
        "UpdateStatement.SqlExpression Where { get; }",
        "UpdateStatement.String Table { get; }",
        "UpdateStatement.override Void Accept(SqlTextWriter)",
        "UpdateStatement.static UpdateStatement Of(String, ReadOnlySpan<Assignment>, SqlExpression)",
    ];

    [Test]
    public async Task ListsThePublicSyntaxTypes()
    {
        await Assert
            .That(string.Join(", ", PublicTypes.Select(type => type.Name)))
            .IsEqualTo(
                "Assignment, ColumnReference, Conjunction, DeleteStatement, Equality, ISqlDialect, InsertStatement, "
                    + "ParameterReference, SelectStatement, SqlExpression, SqlStatement, "
                    + "SqlTextWriter, UpdateStatement"
            );
    }

    [Test]
    public async Task KeepsTheNodeBaseConstructorsInternal()
    {
        foreach (var type in new[] { typeof(SqlStatement), typeof(SqlExpression) })
        {
            var constructors = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );

            await Assert.That(type.IsAbstract).IsTrue();
            await Assert.That(constructors).IsNotEmpty();
            await Assert.That(constructors.All(constructor => constructor.IsAssembly)).IsTrue();
        }
    }

    [Test]
    public async Task SealsEveryNodeAndCreatesItOnlyThroughItsFactory()
    {
        var nodes = PublicTypes.Where(type =>
            type == typeof(Assignment)
            || (
                !type.IsAbstract
                && (
                    typeof(SqlStatement).IsAssignableFrom(type)
                    || typeof(SqlExpression).IsAssignableFrom(type)
                )
            )
        );

        foreach (var node in nodes)
        {
            var constructors = node.GetConstructors(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic
            );

            await Assert.That(node.IsSealed).IsTrue();
            await Assert.That(constructors.All(constructor => constructor.IsPrivate)).IsTrue();
        }
    }

    [Test]
    public async Task DeclaresOneAbstractWritePerConcreteNodeAndNoDefaultImplementation()
    {
        var nodes = PublicTypes
            .Where(type =>
                !type.IsAbstract
                && (
                    typeof(SqlStatement).IsAssignableFrom(type)
                    || typeof(SqlExpression).IsAssignableFrom(type)
                )
            )
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal);

        var writes = typeof(ISqlDialect)
            .GetMethods()
            .Where(method => method.Name == nameof(ISqlDialect.Write))
            .ToArray();

        var written = writes
            .Where(method =>
                method.GetParameters() is [_, { ParameterType: var writer }]
                && writer == typeof(SqlTextWriter)
            )
            .Select(method => method.GetParameters()[0].ParameterType.Name)
            .Order(StringComparer.Ordinal);

        await Assert.That(string.Join(", ", written)).IsEqualTo(string.Join(", ", nodes));
        await Assert.That(written.Count()).IsEqualTo(writes.Length);
        await Assert
            .That(typeof(ISqlDialect).GetMethods().All(method => method.IsAbstract))
            .IsTrue();
    }

    [Test]
    public async Task KeepsThePublicMembersOfTheSyntaxTypes()
    {
        var surface = PublicTypes
            .Append(typeof(PostgreSqlDialect))
            .OrderBy(type => type.Name, StringComparer.Ordinal)
            .SelectMany(PublicSurface.Of);

        await Assert.That(string.Join("\n", surface)).IsEqualTo(string.Join("\n", PublicMembers));
    }
}
