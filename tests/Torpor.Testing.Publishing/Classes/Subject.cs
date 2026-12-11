namespace Torpor.Testing.Publishing.Classes;

/// <summary>An entity with a natural text key under a tenant (ADR-0026).</summary>
public sealed class Subject
{
    private readonly SubjectKey _id;
    private string _title;

    private Subject() => _title = "";

    public Subject(SubjectKey id, string title)
    {
        _id = id;
        _title = title;
    }

    public SubjectKey Id => _id;

    public string Title => _title;
}
