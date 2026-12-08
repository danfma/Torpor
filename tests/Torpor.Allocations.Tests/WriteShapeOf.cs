using System;
using Torpor.Sessions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Allocations.Tests;

internal sealed class WriteShapeOf<TEntity>(
    string name,
    Func<int, TEntity[]> create,
    Action<TEntity, int> modify
) : WriteShape
    where TEntity : class
{
    // One factory per shape, as an application has one: its statement text and caches are paid once.
    private readonly SessionFactory _factory = FactoryOver(
        new ScriptedDriver { SupportsBatches = true, RecordsEvents = false }
    );

    public override string Name => name;

    public override PreparedSession Prepare(int count, bool modified)
    {
        var session = _factory.OpenSession();
        var entities = create(count);

        void AddAll()
        {
            foreach (var entity in entities)
            {
                session.Add(entity);
            }
        }

        if (!modified)
        {
            return new PreparedSession(session, AddAll, count);
        }

        AddAll();
        session.Flush();

        for (var index = 0; index < entities.Length; index++)
        {
            modify(entities[index], index);
        }

        return new PreparedSession(session, static () => { }, count);
    }
}
