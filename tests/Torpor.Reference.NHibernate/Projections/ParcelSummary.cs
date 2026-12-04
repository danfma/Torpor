using System;

namespace Torpor.NHibernateReference.Projections;

/// <summary>
/// A DTO that <c>Transformers.AliasToBean</c> fills from native SQL, through its parameterless
/// constructor and public settable properties.
/// </summary>
public sealed class ParcelSummary
{
    /// <summary>Gets or sets the identifier.</summary>
    public Guid Id { get; set; }

    /// <summary>Gets or sets the label.</summary>
    public string? Label { get; set; }

    /// <summary>Gets or sets a label whose snake_case column name differs from its property name.</summary>
    public string? PlacedLabel { get; set; }

    /// <summary>Gets or sets a non-nullable value-type member.</summary>
    public int Count { get; set; }
}
