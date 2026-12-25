using System;
using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins;

/// <summary>Binds the two keys of one link, for a command of its own or for one of many links.</summary>
internal static class LinkPairBinding
{
    // A column both keys map is written once, and both must hold the same value (ADR-0035).
    public static void Bind(
        in JoinWrite item,
        WriteKind kind,
        object entity,
        JoinStatements statements,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var check = statements.SharedOwnerLeaves is { } shared
            ? new SharedOwnerKeyCheck(shared).Start(binder)
            : null;

        var sink = new ParameterSink(parameters, check ?? binder);

        item.Owner.Host.OwnerKey.BindForInsert(entity, sink);
        check?.BeginCompared();

        if (kind == WriteKind.JoinDelete)
        {
            item.Keys!.BindDelete(item.Position, sink);
        }
        else
        {
            item.Keys!.BindInsert(item.Position, sink);
        }

        if (check is { Matches: false })
        {
            throw new InvalidOperationException(
                $"A link of '{item.Owner.OwnerType.FullName}' with identifier '{item.Owner.Host.OwnerKey.Identify(entity)}' has a target whose key holds another value in a join column both keys share. A shared column holds one value (ADR-0026)."
            );
        }
    }
}
