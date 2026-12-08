using System;

namespace Torpor.Testing.Publishing.Modules;

/// <summary>A tenant-owned row of the academic module, stored in <c>academic.scholarships</c>.</summary>
public sealed class Scholarship
{
    private Scholarship() { }

    public Scholarship(Guid id, string title)
    {
        Id = id;
        Title = title;
    }

    public Guid Id { get; private set; }

    public Guid Tenant { get; private set; }

    public string Title { get; private set; } = "";

    public void Retitle(string title) => Title = title;
}
