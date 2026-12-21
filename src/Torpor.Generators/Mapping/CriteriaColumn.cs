using Torpor.Generators.Mapping.Documents;

namespace Torpor.Generators.Mapping;

/// <summary>A query-nameable column whose criteria shape is derived from its physical mapping.</summary>
internal sealed record CriteriaColumn(PhysicalColumn Source)
{
    public MemberMap Member => Source.Member;

    public MappedColumn Column => Source.Column;

    public string Name => Member.CriteriaNameOf(Column);

    public string ValueType => Column.CriteriaValueType;

    public JsonbConversion? Jsonb => Column.Conversion as JsonbConversion;

    /// <summary>
    /// A generated version cannot be bound as uint or ordered (ADR-0016, Decision 3), and a JSON
    /// document column emits typed <c>jsonb</c> criteria descriptors (ADR-0037) instead of flat
    /// column descriptors.
    /// </summary>
    public CriteriaDescriptor? Descriptor =>
        Member.IsGeneratedVersion || !Column.AllowsCriteria ? null
        : Column.Conversion is JsonbConversion ? CriteriaDescriptor.JsonColumn
        : Column.ProviderIsText ? CriteriaDescriptor.TextColumn
        : CriteriaDescriptor.Column;

    public string? NonComparabilityReason(string criteriaType) =>
        Member.IsGeneratedVersion ? "it is a database-generated version (ADR-0016)"
        : Descriptor == CriteriaDescriptor.JsonColumn
            ? $"it is a jsonb document; query nested paths with {criteriaType}.{Name} in criteria or a hand-written repository method"
        : null;

    public int Ordinal => Source.Ordinal;

    public static CriteriaColumn Of(PhysicalColumn physical) => new(physical);
}
