namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A seat of a class group: its key and both its references are composite (ADR-0026), and the
/// <c>tenant_id</c> column is shared by the key and the references, which only read it. The
/// references hold only the key (ADR-0022, Decision 3): a full reference to a composite-key target
/// is refused until it can be loaded.
/// </summary>
public sealed class Seat
{
    private readonly SeatKey _id;
    private string _label;
    private ClassGroupKey _classGroup;
    private SubjectKey? _subject;

    private Seat() => _label = "";

    public Seat(SeatKey id, string label)
    {
        _id = id;
        _label = label;
    }

    public SeatKey Id => _id;

    public string Label => _label;

    public ClassGroupKey ClassGroupId => _classGroup;

    public SubjectKey? SubjectId => _subject;

    public void Relabel(string label) => _label = label;

    public void SeatIn(ClassGroup group) => _classGroup = group.Id;

    public void SeatIn(ClassGroupKey group) => _classGroup = group;

    public void Study(Subject subject) => _subject = subject.Id;

    public void Study(SubjectKey subject) => _subject = subject;

    public void StudyNothing() => _subject = null;
}
