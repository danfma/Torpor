using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing;

public sealed class Book
{
    private readonly Guid _id;
    private string _title;
    private Reference<Imprint, Guid> _imprint;

    public Book(Guid id, string title, Imprint imprint)
    {
        _id = id;
        _title = title;
        _imprint = imprint;
    }

    private Book() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    public Imprint Imprint => _imprint.Target;
}
