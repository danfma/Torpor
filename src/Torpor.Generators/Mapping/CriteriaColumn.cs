namespace Torpor.Generators.Mapping;

/// <summary>A domain-typed criteria descriptor at its physical shape ordinal, compared by value.</summary>
internal sealed record CriteriaColumn(
    string Name,
    string ValueType,
    string DescriptorType,
    MappedColumn Column,
    int Ordinal
)
{
    public static CriteriaColumn Of(PhysicalColumn physical) =>
        new(
            physical.Member.CriteriaNameOf(physical.Column),
            physical.Column.CriteriaValueType,
            physical.Column.ProviderIsText ? "TextColumn" : "Column",
            physical.Column,
            physical.Ordinal
        );
}
