using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Tenancy;

public sealed class TenantFolder : IIdentified<Guid>
{
    // Replaced by a persistent bag when attached to a session.
#pragma warning disable CA1859
    private IList<TenantDocument> _documents = new List<TenantDocument>();
#pragma warning restore CA1859

    private TenantFolder() { }

    public TenantFolder(Guid id, string title, Guid tenant = default)
    {
        Id = id;
        Title = title;
        Tenant = tenant;
    }

    public Guid Id { get; private set; }
    public Guid Tenant { get; private set; }
    public string Title { get; private set; } = "";
    public int Version { get; private set; }
    public IEnumerable<TenantDocument> Documents => _documents;

    public void Retitle(string title) => Title = title;

    public void Add(TenantDocument document)
    {
        _documents.Add(document);
        document.PlaceIn(this);
    }
}

public sealed class TenantDocument
{
    private Reference<TenantFolder, Guid> _folder;

    private TenantDocument() { }

    public TenantDocument(Guid id, string title, Guid tenant = default)
    {
        Id = id;
        Title = title;
        Tenant = tenant;
    }

    public Guid Id { get; private set; }
    public Guid Tenant { get; private set; }
    public string Title { get; private set; } = "";
    public Reference<TenantFolder, Guid> Folder => _folder;

    public void Retitle(string title) => Title = title;

    public void PlaceIn(TenantFolder folder) => _folder = folder;

    public void PointAt(Guid id) => _folder = id;
}
