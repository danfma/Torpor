namespace Torpor.Samples.Tests.Pages;

/// <summary>An entity identified by a reference type, whose key is never NULL.</summary>
public sealed class Page
{
    private readonly string _slug;
    private string _title;

    public Page(string slug, string title)
    {
        _slug = slug;
        _title = title;
    }

    private Page()
    {
        _slug = "";
        _title = "";
    }

    public string Slug => _slug;

    public string Title => _title;

    public void Retitle(string title) => _title = title;
}
