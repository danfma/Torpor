using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Mapping;

/// <summary>
/// Writes the DDL of the enum columns of a catalog: the native types first, then the check
/// constraints, each quoted by the dialect (ADR-0021, Decision 9). The syntax is PostgreSQL's, the
/// only database Torpor targets.
/// </summary>
internal static class EnumDdlWriter
{
    public static IReadOnlyList<EnumDdlStatement> Write(
        IEnumerable<EnumColumnDefinition> columns,
        ISqlDialect dialect
    )
    {
        ArgumentNullException.ThrowIfNull(dialect);

        var definitions = columns.ToList();

        return [.. Types(definitions, dialect), .. Constraints(definitions, dialect)];
    }

    private static List<EnumDdlStatement> Types(
        List<EnumColumnDefinition> definitions,
        ISqlDialect dialect
    )
    {
        var types = new Dictionary<string, EnumDdlStatement>(StringComparer.Ordinal);

        foreach (var definition in definitions.Where(d => d.Kind == EnumColumnKind.Native))
        {
            var statement = new EnumDdlStatement(
                EnumDdlKind.CreateType,
                null,
                definition.Name,
                $"CREATE TYPE {QuotedType(definition.Name, dialect)} AS ENUM ({Literals(definition.Labels)})"
            );

            AddOnce(types, definition.Name, statement, $"native enum type '{definition.Name}'");
        }

        return [.. types.Values.OrderBy(type => type.Name, StringComparer.Ordinal)];
    }

    private static List<EnumDdlStatement> Constraints(
        List<EnumColumnDefinition> definitions,
        ISqlDialect dialect
    )
    {
        var constraints = new Dictionary<string, EnumDdlStatement>(StringComparer.Ordinal);

        foreach (var definition in definitions.Where(d => d.Kind != EnumColumnKind.Native))
        {
            var statement = new EnumDdlStatement(
                EnumDdlKind.AddCheckConstraint,
                definition.Table,
                definition.Name,
                $"ALTER TABLE {QuotedTable(definition.Table, dialect)} "
                    + $"ADD CONSTRAINT {dialect.QuoteIdentifier(definition.Name)} "
                    + $"CHECK ({Condition(definition, dialect)})"
            );

            var key = $"{definition.Table}\0{definition.Name}";

            AddOnce(
                constraints,
                key,
                statement,
                $"constraint '{definition.Name}' of table '{definition.Table}'"
            );
        }

        return
        [
            .. constraints
                .Values.OrderBy(c => c.Table!.Value.Schema ?? "", StringComparer.Ordinal)
                .ThenBy(c => c.Table!.Value.Name, StringComparer.Ordinal)
                .ThenBy(c => c.Name, StringComparer.Ordinal),
        ];
    }

    private static string Condition(EnumColumnDefinition definition, ISqlDialect dialect)
    {
        var column = dialect.QuoteIdentifier(definition.Column);

        return definition.Kind switch
        {
            EnumColumnKind.Text => $"{column} IN ({Literals(definition.Labels)})",
            EnumColumnKind.Numeric => $"{column} IN ({Numbers(definition.Values)})",
            _ => $"({column} & ~{Number(definition.Values[0], parenthesizeNegative: true)}) = 0",
        };
    }

    private static void AddOnce(
        Dictionary<string, EnumDdlStatement> statements,
        string key,
        EnumDdlStatement statement,
        string description
    )
    {
        if (!statements.TryAdd(key, statement) && statements[key].Sql != statement.Sql)
        {
            throw new InvalidOperationException(
                $"Two mappings declare the {description} differently: '{statements[key].Sql}' and '{statement.Sql}'."
            );
        }
    }

    private static string Literals(IEnumerable<string> labels) =>
        string.Join(
            ", ",
            labels.Select(label => $"'{label.Replace("'", "''", StringComparison.Ordinal)}'")
        );

    private static string Numbers(IEnumerable<long> values) =>
        string.Join(", ", values.Select(value => Number(value, parenthesizeNegative: false)));

    private static string Number(long value, bool parenthesizeNegative)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);

        return parenthesizeNegative && value < 0 ? $"({text})" : text;
    }

    private static string QuotedTable(TableName table, ISqlDialect dialect) =>
        table.Schema is null
            ? dialect.QuoteIdentifier(table.Name)
            : $"{dialect.QuoteIdentifier(table.Schema)}.{dialect.QuoteIdentifier(table.Name)}";

    private static string QuotedType(string name, ISqlDialect dialect)
    {
        var dot = name.IndexOf('.', StringComparison.Ordinal);

        return dot < 0
            ? dialect.QuoteIdentifier(name)
            : $"{dialect.QuoteIdentifier(name[..dot])}.{dialect.QuoteIdentifier(name[(dot + 1)..])}";
    }
}
