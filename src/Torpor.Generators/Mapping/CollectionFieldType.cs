namespace Torpor.Generators.Mapping;

/// <summary>The type a <c>OneToMany</c> field is declared as (ADR-0009): <c>IList&lt;TChild&gt;</c>.</summary>
internal static class CollectionFieldType
{
    private const string Name = "System.Collections.Generic.IList";

    /// <summary>The open type as generated code names it, before its type argument.</summary>
    public const string Qualified = "global::" + Name;

    /// <summary>The metadata name of the definition, to construct it over a child type.</summary>
    public const string MetadataName = Name + "`1";
}
