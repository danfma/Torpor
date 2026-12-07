using System;
using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing;

public sealed class Book
{
    private readonly Guid _id;
    private string _title;
    private LazyRef<Imprint, Guid> _imprint;

    public Book(Guid id, string title, Imprint imprint)
    {
        _id = id;
        _title = title;
        _imprint.Set(imprint, imprint.Id);
    }

    private Book() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    public Imprint Imprint => _imprint.Value!;
}
