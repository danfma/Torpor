namespace Torpor.Npgsql.Scenarios.Topics;

/// <summary>
/// A topic keyed by a code under a case-insensitive collation, so the database matches
/// <c>"ABC"</c> to the row <c>"abc"</c>.
/// </summary>
public sealed class Topic
{
    private readonly string _code;
    private string _title;

    public Topic(string code, string title)
    {
        _code = code;
        _title = title;
    }

    private Topic()
    {
        _code = "";
        _title = "";
    }

    public string Code => _code;

    public string Title => _title;

    public void Retitle(string title) => _title = title;
}
