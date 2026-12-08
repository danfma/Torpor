using System;
using Torpor.Sessions;

namespace Torpor.Allocations.Tests;

/// <summary>
/// A session ready for one flush, seen only through its public seams: add the entities, flush them.
/// What the pinned tests measure.
/// </summary>
internal sealed class PreparedSession(ISession session, Action addAll, int count) : IDisposable
{
    public ISession Session => session;

    public int Count => count;

    public void AddAll() => addAll();

    public void Flush() => session.Flush();

    public void Dispose() => session.Dispose();
}
