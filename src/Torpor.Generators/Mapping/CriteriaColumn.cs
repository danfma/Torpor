namespace Torpor.Generators.Mapping;

/// <summary>A query-nameable column whose criteria shape is derived from its physical mapping.</summary>
internal sealed record CriteriaColumn(PhysicalColumn Source)
{
    public MemberMap Member => Source.Member;

    public MappedColumn Column => Source.Column;

    public string Name => Member.CriteriaNameOf(Column);

    public string ValueType => Column.CriteriaValueType;

    /// <summary>
    /// A generated version cannot be bound as uint or ordered (ADR-0016, Decision 3); a conversion
    /// may also override the descriptor kind (for example <c>jsonb</c>, ADR-0037).
    /// </summary>
    public CriteriaDescriptor? Descriptor =>
        Member.IsGeneratedVersion || !Column.AllowsCriteria
            ? null
            : Column.Conversion?.CriteriaDescriptor
                ?? (
                    Column.ProviderIsText
                        ? CriteriaDescriptor.TextColumn
                        : CriteriaDescriptor.Column
                );

    public int Ordinal => Source.Ordinal;

    public string? NonComparabilityReason(string criteriaType) =>
        Member.IsGeneratedVersion
            ? "it is a database-generated version (ADR-0016)"
            : Column.Conversion?.NonComparabilityReason(criteriaType, Name);

    public static CriteriaColumn Of(PhysicalColumn physical) => new(physical);
}
