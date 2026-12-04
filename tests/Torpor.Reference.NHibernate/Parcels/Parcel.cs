using System;

namespace Torpor.Reference.NHibernate.Parcels;

/// <summary>
/// A parcel, the only entity of the reference mapping. Its identifier is assigned by the caller, so
/// NHibernate delays the <c>INSERT</c> of a saved parcel until a flush.
/// </summary>
public sealed class Parcel
{
    private readonly Guid _id;
    private string _label;

    private Parcel(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Parcel()
        : this(Guid.Empty, string.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the label.</summary>
    public string Label => _label;

    /// <summary>Creates a parcel that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="label">The label.</param>
    /// <returns>The new parcel.</returns>
    public static Parcel Labelled(Guid id, string label) => new(id, label);

    /// <summary>Changes the label in memory, which makes a loaded parcel dirty.</summary>
    /// <param name="label">The new label.</param>
    public void Relabel(string label) => _label = label;
}
