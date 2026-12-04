using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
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

    [Test]
    public async Task ListsThePublicSyntaxTypes()
    {
        await Assert
            .That(string.Join(", ", PublicTypes.Select(type => type.Name)))
            .IsEqualTo(
                "Assignment, ColumnReference, Conjunction, Equality, ISqlDialect, InsertStatement, "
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
            await Assert.That(node.IsSealed).IsTrue();
            await Assert.That(node.GetConstructors()).IsEmpty();
        }
    }
}
