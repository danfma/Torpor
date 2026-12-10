using System.Collections.Generic;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>An entity versioned by a counter and by <c>xmin</c> in turn, which records how its updates were bound.</summary>
internal sealed class Ledger(string id, string name)
{
    public string Id { get; } = id;

    public string Name { get; set; } = name;

    public int Version { get; set; }

    public uint RowVersion { get; set; }

    /// <summary>Gets how each <c>BindUpdate</c> was called: <c>empty</c> or <c>set</c>, then the version write.</summary>
    public List<string> Binds { get; } = [];
}
