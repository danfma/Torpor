using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A seat of a class group: its key and both its references are composite (ADR-0026), and the
/// <c>tenant_id</c> column is shared by the key and the references, which only read it.
/// </summary>
public sealed class Seat
{
    private readonly SeatKey _id;
    private string _label;
    private LazyRef<ClassGroup, ClassGroupKey> _classGroup;
    private LazyRef<Subject, SubjectKey> _subject;

    private Seat() => _label = "";

    public Seat(SeatKey id, string label)
    {
        _id = id;
        _label = label;
    }

    public SeatKey Id => _id;

    public string Label => _label;

    public ClassGroup? ClassGroup => _classGroup.Value;

    public ClassGroupKey? ClassGroupId => _classGroup.HasValue ? _classGroup.Id : null;

    public Subject? Subject => _subject.Value;

    public SubjectKey? SubjectId => _subject.HasValue ? _subject.Id : null;

    public void Relabel(string label) => _label = label;

    public void SeatIn(ClassGroup group) => _classGroup.Set(group, group.Id);

    public void Study(Subject subject) => _subject.Set(subject, subject.Id);

    public void StudyNothing() => _subject = default;
}
