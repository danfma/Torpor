namespace Torpor.Samples.Tests.CompositeKeys;

internal sealed class Group
{
    private readonly GroupKey _id;
    private string _name = "";
    private readonly int _version;

    private Group() { }

    public Group(GroupKey id, string name)
    {
        _id = id;
        _name = name;
        _version = 0;
    }

    public GroupKey Id => _id;

    public string Name => _name;

    public int Version => _version;

    public void Rename(string name) => _name = name;
}
