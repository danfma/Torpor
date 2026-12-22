using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using Torpor.Generators.Mapping;
using Torpor.Generators.Mapping.Emission;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Tests.Mapping;

public sealed class EntityCriteriaColumnsTests
{
    [Test]
    public async Task CriteriaColumnsFlattenComponentsAndReferenceKeysInPhysicalOrder()
    {
        var map = OrderMap();

        var columns = string.Join(
            "\n",
            map.CriteriaColumns.Select(column =>
                $"{column.Name}: {column.ValueType}, {column.Descriptor}, {column.Ordinal}"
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
                RowVersion: uint, , 7
                TotalAmount: decimal, Column, 8
                TotalCurrency: string, TextColumn, 9
                CustomerId: global::System.Guid, Column, 10
                """
            );

        await Assert.That(map.IdentifierIsPublic).IsTrue();
    }

    [Test]
    public async Task GeneratedVersionIsInTheCriteriaListAtItsPhysicalOrdinalButIsNotEmitted()
    {
        var map = OrderMap();
        var version = map.CriteriaColumns.FirstOrDefault(column => column.Name == "RowVersion");

        await Assert.That(version).IsNotNull();
        await Assert.That(map.CriteriaColumns[7].Name).IsEqualTo("RowVersion");
        await Assert.That(version!.Ordinal).IsEqualTo(7);
        await Assert.That(version.Descriptor).IsNull();
        await Assert.That(ColumnsEmitter.Emit(ColumnsTarget.Of(map))).DoesNotContain("RowVersion");
        await Assert.That(ContextEntity.Of(map).Columns[7].IsComparable).IsFalse();
    }

    [Test]
    public async Task MappingComparesByValueAcrossIndependentReads()
    {
        var first = OrderMap();
        var second = OrderMap();

        await Assert.That(first.Equals(second)).IsTrue();
        await Assert.That(first.GetHashCode()).IsEqualTo(second.GetHashCode());
    }

    [Test]
    public async Task MappingVisibilityParticipatesInValueEqualityAndDescriptorVisibility()
    {
        var map = OrderMap() with { MappingIsPublic = true };
        var hidden = map with { MappingIsPublic = false };

        await Assert.That(map.CriteriaIsPublic).IsTrue();
        await Assert.That(hidden.CriteriaIsPublic).IsFalse();
        await Assert.That(map.Equals(hidden)).IsFalse();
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
