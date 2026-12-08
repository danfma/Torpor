using System.Linq;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// What a session context needs of one mapped entity: its type, identifier, typed columns and
/// table, by value so the pipeline can cache it. Built from the mapping generator's own
/// <see cref="EntityMap"/>, because a generator never sees another generator's output.
/// </summary>
internal sealed record ContextEntity(
    string Identity,
    string EntityType,
    string Name,
    string ColumnsType,
    string IdType,
    string Table,
    EquatableArray<ContextColumn> Columns
)
{
    /// <summary>The column a path names (<c>Status</c>, <c>Total.Amount</c>), ignoring case.</summary>
    public ContextColumn? ColumnAt(string path) =>
        Columns.FirstOrDefault(column =>
            string.Equals(column.Path, path, System.StringComparison.OrdinalIgnoreCase)
        );

    /// <summary>The column a method parameter names (<c>status</c>, <c>customerId</c>, <c>totalAmount</c>).</summary>
    public ContextColumn? ColumnNamed(string parameter) =>
        Columns.FirstOrDefault(column =>
            string.Equals(column.CriteriaName, parameter, System.StringComparison.OrdinalIgnoreCase)
        );

    /// <summary>The member paths of a component (<c>Total</c> → <c>Total.Amount</c>, <c>Total.Currency</c>).</summary>
    public string[] ComponentPaths(string component) =>
        [
            .. Columns
                .Where(column =>
                    column.Path.StartsWith(
                        component + ".",
                        System.StringComparison.OrdinalIgnoreCase
                    )
                )
                .Select(column => column.Path),
        ];

    public static ContextEntity Of(EntityMap map)
    {
        var prefix = map.Namespace is null ? "global::" : $"global::{map.Namespace}.";

        var columns = map.PhysicalColumns.Select(physical => new ContextColumn(
            physical.Member.IsComponent
                ? $"{physical.Member.Name}.{physical.Column.Name}"
                : physical.Member.Name + (physical.Member.IsReference ? "Id" : ""),
            physical.Member.CriteriaNameOf(physical.Column),
            physical.Column.CriteriaValueType.TrimEnd('?'),
            physical.Column.ColumnName,
            physical.Column.NullHandling == NullHandling.ReadAsNull,
            !physical.Member.IsGeneratedVersion
        ));

        return new ContextEntity(
            map.EntityIdentity,
            map.EntityType,
            map.EntityName,
            prefix + map.CriteriaType,
            map.Identity.FieldType,
            map.Table.Display,
            EquatableArray.From(columns)
        );
    }
}

/// <summary>
/// One typed column of an entity: the path a query names it by, the <c>&lt;Stem&gt;Columns</c>
/// member, the domain value type it compares with, the SQL column and whether it can be queried
/// (a database-generated version cannot, ADR-0016).
/// </summary>
internal sealed record ContextColumn(
    string Path,
    string CriteriaName,
    string ValueType,
    string ColumnName,
    bool IsNullable,
    bool IsQueryable
);
