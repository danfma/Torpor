using System;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>An unversioned entity with three updatable columns, the target of the stateless writes under observation.</summary>
public sealed class Memo
{
    private readonly Guid _id;
    private string _title = string.Empty;
    private string? _body;
    private int _priority;

    private Memo(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Memo()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets or sets the title.</summary>
    public string Title
    {
        get => _title;
        set => _title = value;
    }

    /// <summary>Gets or sets the body.</summary>
    public string? Body
    {
        get => _body;
        set => _body = value;
    }

    /// <summary>Gets or sets the priority.</summary>
    public int Priority
    {
        get => _priority;
        set => _priority = value;
    }

    /// <summary>Creates a memo that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="title">The title.</param>
    /// <param name="body">The body.</param>
    /// <param name="priority">The priority.</param>
    /// <returns>The new memo.</returns>
    public static Memo Create(Guid id, string title, string? body, int priority) =>
        new(id)
        {
            _title = title,
            _body = body,
            _priority = priority,
        };
}
