using System;
using System.Data.Common;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The insert of an entry: the entity's columns and, for the child of a key-owning collection
/// (ADR-0019), its owner's key after every mapped column.
/// </summary>
internal static class EntryInsert<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    /// <summary>
    /// Binds the insert of an entry. A key that shares columns with the child is bound through
    /// <see cref="SharedOwnerKeyCheck"/>, which refuses a child whose shared column holds another
    /// value than its owner's key (ADR-0026, Decision 4).
    /// </summary>
    /// <returns>The statement of the insert.</returns>
    public static string Prepare(
        EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> writer,
        OwnerKeyEdge? ownerKey,
        in OwnerLinks links,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        int index,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var entity = entries.EntityAt(index);

        if (ownerKey is not { } edge)
        {
            return writer.Insert(entity, new ParameterSink(parameters, binder));
        }

        if (!edge.Owns(entity))
        {
            return writer.InsertUnowned(entity, new ParameterSink(parameters, binder));
        }

        if (edge.SharedOrdinals is null)
        {
            var sink = new ParameterSink(parameters, binder);
            var statement = writer.Insert(entity, sink);

            BindOwnerKey(in links, entries, index, edge, sink);

            return statement;
        }

        // One per insert, so only a composite owner key that shares a column pays for it.
        var check = new SharedOwnerKeyCheck(edge).Start(binder);
        var checkedSink = new ParameterSink(parameters, check);
        var checkedStatement = writer.Insert(entity, checkedSink);

        check.BeginCompared();
        BindOwnerKey(in links, entries, index, edge, checkedSink);

        if (!check.Matches)
        {
            throw check.Refusal(
                edge,
                $"'{entity.GetType().Name}' with identifier '{entries.IdAt(index)}'"
            );
        }

        return checkedStatement;
    }

    private static void BindOwnerKey(
        in OwnerLinks links,
        EntityEntryTable<TEntity, TId, TSnapshot> entries,
        int index,
        OwnerKeyEdge edge,
        ParameterSink sink
    )
    {
        if (!links.TryBind(index, sink))
        {
            throw TrackingRefusals<TEntity, TId>.UnownedChild(
                entries.EntityAt(index),
                entries.IdAt(index),
                edge
            );
        }
    }
}
