using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>
/// The column-array binding generated for each concrete type binds its arrays in the parameter
/// order of <see cref="EntityStatements.ColumnArrayFullUpdateFor"/> for that type.
/// </summary>
public sealed partial class TphGeneratedSliceBindingTests
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Test]
    public async Task ASubtypeBindsItsColumnsAsItsStatementNumbersThem()
    {
        var bound = Bind(new AirFreight(Id, revision: 7, weight: 12, flight: "LH400", legs: 2));

        await Assert
            .That(bound)
            .IsEquivalentTo(
                ["weight=12", "flight=LH400", "legs=2", "revision=8", $"id={Id}", "revision=7"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task ASubtypeBindsTheColumnsItInheritsAsItsStatementNumbersThem()
    {
        var bound = Bind(
            new SeaFreight(Id, revision: 3, weight: 40, carrier: "MSC", vessel: "Aurora", berth: 9)
        );

        await Assert
            .That(bound)
            .IsEquivalentTo(
                [
                    "weight=40",
                    "carrier=MSC",
                    "vessel=Aurora",
                    "berth=9",
                    "revision=4",
                    $"id={Id}",
                    "revision=3",
                ],
                CollectionOrdering.Matching
            );
    }

    private static List<string> Bind(Freight entity) =>
        Bind<FreightPersistence, Freight, Guid, FreightSnapshot>(entity);

    /// <summary>
    /// Binds <paramref name="entity"/> alone and pairs each array with the column the statement
    /// compares or sets with it, in parameter order.
    /// </summary>
    private static List<string> Bind<TPersistence, TEntity, TId, TSnapshot>(TEntity entity)
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
    {
        var tag = TPersistence.TypeTagOf(entity);

        var statements = new EntityStatements(
            TPersistence.Shape,
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions: TPersistence.ColumnDefinitions,
            concreteTypeCount: TPersistence.ConcreteTypeCount,
            updatableColumnsFor: TPersistence.UpdatableColumnsFor,
            insertColumnsFor: TPersistence.InsertColumnsFor
        );

        var binder = new RecordingBinder();

        using var lease = TPersistence.BindUpdateSlicesFor(
            tag,
            new[] { entity },
            tenant: null,
            parameters: null!,
            binder
        );

        var columns = StatementParameter()
            .Matches(statements.ColumnArrayFullUpdateFor(tag))
            .OrderBy(match => int.Parse(match.Groups["index"].Value, CultureInfo.InvariantCulture))
            .Select(match => match.Groups["column"].Value)
            .ToList();

        // A missing or an extra array would shift every parameter after it.
        return columns.Count == binder.FirstRow.Count
            ? columns.Zip(binder.FirstRow, (column, value) => $"{column}={value}").ToList()
            : [$"{binder.FirstRow.Count} arrays for {columns.Count} parameters"];
    }

    [GeneratedRegex("\"(?<column>[^\"]+)\" = \"v\"\\.\"c(?<index>\\d+)\"")]
    private static partial Regex StatementParameter();

    /// <summary>Keeps the value each array holds for the first row, in the order they were bound.</summary>
    private sealed class RecordingBinder : IColumnArrayBinder
    {
        public List<string> FirstRow { get; } = [];

        public void AddSlice<T>(DbParameterCollection parameters, ArraySegment<T> values)
            where T : notnull => Record(values[0]);

        public void AddNullableValueSlice<T>(
            DbParameterCollection parameters,
            ArraySegment<T?> values
        )
            where T : struct => Record(values[0]);

        public void AddNullableReferenceSlice<T>(
            DbParameterCollection parameters,
            ArraySegment<T?> values
        )
            where T : class => Record(values[0]);

        private void Record<T>(T value) =>
            FirstRow.Add(Convert.ToString(value, CultureInfo.InvariantCulture)!);
    }
}
