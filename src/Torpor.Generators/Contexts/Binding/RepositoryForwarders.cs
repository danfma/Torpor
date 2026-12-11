using System;
using System.Collections.Generic;
using Torpor.Generators.Contexts.Queries;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The forwarders of a repository, typed by its entity: the identifier type is the mapping's, so a
/// call with another type does not compile (ADR-0023, Decision 3). One list serves the emitter,
/// which writes them, and the binder, which refuses a query that would declare one again.
/// </summary>
internal static class RepositoryForwarders
{
    /// <summary>
    /// The forwarders of an entity's repository, given what the collection that owns the entity
    /// owns of it. The child of a collection that owns its key (ADR-0019) gets no <c>Add</c>: the
    /// session refuses at flush a child that is in no collection and takes as redundant one that
    /// is, so the typed repository does not offer the call (ADR-0023, Decision 2).
    /// </summary>
    public static IReadOnlyList<Forwarder> Of(ContextEntity entity, ChildOwnership ownership)
    {
        var id = new ForwarderParameter(entity.IdType, entity.IdIdentity, "TId", "id");
        var instance = new ForwarderParameter(entity.Type, entity.Identity, "TEntity", "entity");

        var fetch = new ForwarderParameter(
            $"{ContextNames.Association}<{entity.Type}>",
            $"{ContextNames.AssociationIdentity}<{entity.Identity}>",
            "Association<TEntity>",
            "fetch"
        );

        var token = new ForwarderParameter(
            ContextNames.CancellationToken,
            ContextNames.CancellationTokenIdentity,
            "CancellationToken",
            "cancellationToken",
            IsOptional: true
        );

        var found = $"{entity.Type}?";
        var awaited = $"{ContextNames.ValueTask}<{entity.Type}?>";
        string[] keyed = [entity.Type, entity.IdType];
        string[] typed = [entity.Type];

        var add = new Forwarder(
            "Add",
            "Tracks a new entity so the next flush inserts it, as ISession.Add does.",
            "void",
            typed,
            [instance]
        );

        return
        [
            new Forwarder(
                "Get",
                "Gets an entity by its identifier, as ISession.Get does.",
                found,
                keyed,
                [id]
            ),
            new Forwarder(
                "GetAsync",
                "Gets an entity by its identifier asynchronously, as ISession.GetAsync does.",
                awaited,
                keyed,
                [id, token]
            ),
            new Forwarder(
                "Get",
                "Gets an entity by its identifier with one association loaded, as ISession.Get does.",
                found,
                keyed,
                [id, fetch]
            ),
            new Forwarder(
                "GetAsync",
                "Gets an entity by its identifier with one association loaded, asynchronously, as ISession.GetAsync does.",
                awaited,
                keyed,
                [id, fetch, token]
            ),
            .. ownership == ChildOwnership.RowsAndKey ? Array.Empty<Forwarder>() : [add],
            new Forwarder(
                "Delete",
                "Marks an entity for deletion, as ISession.Delete does.",
                "void",
                typed,
                [instance]
            ),
            new Forwarder(
                "Query",
                "Creates a typed criteria query of the entity, as ISession.Query does.",
                $"{ContextNames.Criteria}<{entity.Type}>",
                typed,
                []
            ),
        ];
    }
}
