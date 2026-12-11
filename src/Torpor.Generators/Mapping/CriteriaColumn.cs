namespace Torpor.Generators.Mapping;

/// <summary>A query-nameable column whose criteria shape is derived from its physical mapping.</summary>
internal sealed record CriteriaColumn(PhysicalColumn Source)
{
    public MemberMap Member => Source.Member;

    public MappedColumn Column => Source.Column;

    public string Name => Member.CriteriaNameOf(Column);

    public string ValueType => Column.CriteriaValueType;

    /// <summary>
    /// A generated version cannot be bound as uint or ordered (ADR-0016, Decision 3), and a column
    /// whose storage offers no comparison, a JSON document (ADR-0027, Decision 8), has no descriptor.
    /// </summary>
    public CriteriaDescriptor? Descriptor =>
        Member.IsGeneratedVersion || !Column.AllowsCriteria ? null
        : Column.ProviderIsText ? CriteriaDescriptor.TextColumn
        : CriteriaDescriptor.Column;

    public int Ordinal => Source.Ordinal;

    public static CriteriaColumn Of(PhysicalColumn physical) => new(physical);
}
