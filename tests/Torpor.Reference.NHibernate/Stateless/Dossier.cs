using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// A versioned owner with an inverse, cascading bag of <see cref="Sheet"/>. It is not sealed and
/// exposes virtual members, because NHibernate's lazy many-to-one of <see cref="Sheet"/> is a proxy
/// subclass of it.
/// </summary>
public class Dossier
{
    private readonly Guid _id;

    // NHibernate writes the version by reflection.
#pragma warning disable CS0649
    private readonly int _version;
#pragma warning restore CS0649
    private string _title = string.Empty;
    private readonly IList<Sheet> _sheets = new List<Sheet>();

    private Dossier(Guid id) => _id = id;

    // NHibernate creates hydrated instances and proxies through this constructor.
    protected Dossier()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public virtual Guid Id => _id;

    /// <summary>Gets the version NHibernate keeps.</summary>
    public virtual int Version => _version;

    /// <summary>Gets or sets the title; reading it initializes a proxy.</summary>
    public virtual string Title
    {
        get => _title;
        set => _title = value;
    }

    /// <summary>Gets the sheets: a lazy collection once NHibernate loads the dossier.</summary>
    public virtual IList<Sheet> Sheets => _sheets;

    /// <summary>Creates a dossier that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="title">The title.</param>
    /// <returns>The new dossier.</returns>
    public static Dossier Create(Guid id, string title) => new(id) { _title = title };
}

/// <summary>A child of <see cref="Dossier"/> that maps its own reference, with no version.</summary>
public sealed class Sheet
{
    private readonly Guid _id;
    private Dossier? _dossier;

    private Sheet(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Sheet()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the dossier: a proxy until something other than its identifier is read.</summary>
    public Dossier? Dossier => _dossier;

    /// <summary>Creates a sheet that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="dossier">The dossier.</param>
    /// <returns>The new sheet.</returns>
    public static Sheet In(Guid id, Dossier dossier) => new(id) { _dossier = dossier };
}
