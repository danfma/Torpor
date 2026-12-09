using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Mapping;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Tests.Mapping;

public sealed class EntityCriteriaColumnsTests
{
    [Test]
    public async Task CriteriaColumnsFlattenComponentsAndReferenceKeysButExcludeGeneratedVersion()
    {
        var map = OrderMap();

        var columns = string.Join(
            "\n",
            map.CriteriaColumns.Select(column =>
                $"{column.Name}: {column.ValueType}, {column.DescriptorType}, {column.Ordinal}"
            )
        );

        await Assert
            .That(columns)
            .IsEqualTo(
                """
                Id: global::System.Guid, Column, 0
                Number: global::Shop.OrderNumber, TextColumn, 1
                Status: global::Shop.OrderStatus, TextColumn, 2
                Quantity: long, Column, 3
                Weight: decimal, Column, 4
                Priority: int, Column, 5
                Notes: string, TextColumn, 6
                TotalAmount: decimal, Column, 8
                TotalCurrency: string, TextColumn, 9
                CustomerId: global::System.Guid, Column, 10
                """
            );

        await Assert.That(map.IdentifierIsPublic).IsTrue();
        await Assert.That(map.NonComparableVersionColumn!.Name).IsEqualTo("RowVersion");
        await Assert.That(map.NonComparableVersionColumn.Ordinal).IsEqualTo(7);
    }

    [Test]
    public async Task CriteriaColumnsAndMappingCompareByValueAcrossIndependentReads()
    {
        var first = OrderMap();
        var second = OrderMap();

        await Assert.That(first.CriteriaColumns.Equals(second.CriteriaColumns)).IsTrue();

        await Assert
            .That(first.CriteriaColumns.GetHashCode())
            .IsEqualTo(second.CriteriaColumns.GetHashCode());

        await Assert.That(first.Equals(second)).IsTrue();
        await Assert.That(first.GetHashCode()).IsEqualTo(second.GetHashCode());
    }

    [Test]
    public async Task IdentifierVisibilityFollowsItsMappedValueType()
    {
        var map = OrderMap();

        var hidden = map with
        {
            Members = EquatableArray.From(
                map.Members.Select(member =>
                    member.IsIdentity
                        ? member with
                        {
                            Columns = EquatableArray.From(
                                member.Columns.Select(column =>
                                    column with
                                    {
                                        ValueIsPublic = false,
                                    }
                                )
                            ),
                        }
                        : member
                )
            ),
        };

        await Assert.That(hidden.IdentifierIsPublic).IsFalse();
        await Assert.That(map.IdentifierIsPublic).IsTrue();
    }

    private static EntityMap OrderMap()
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(CriteriaColumnSources.Domain),
            CriteriaColumnSources.Mappings
        );

        var result = GeneratorHarness
            .Driver()
            .RunGenerators(compilation)
            .GetRunResult()
            .Results.Single();

        return result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<MappingResult>()
            .Select(mapping => mapping.Map)
            .OfType<EntityMap>()
            .Single(map => map.EntityName == "Order");
    }
}
