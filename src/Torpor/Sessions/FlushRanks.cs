using System;
using System.Collections.Generic;

namespace Torpor.Sessions;

/// <summary>
/// The flush rank of every entity type, from the graph of its many-to-one references (ADR-0008,
/// Decision 6): <c>0</c> for a type that references nothing, otherwise <c>1 + max</c> of the ranks of
/// its targets. A flush inserts and updates in ascending rank and deletes in descending rank, so a
/// parent is inserted before the children that reference it and deleted after them.
/// </summary>
/// <remarks>
/// A rank orders types, so a self-reference or a cycle has no rank: the generator rejects them at
/// build time (TORP0031) and this is the guard for a catalog built by hand or from another version.
/// </remarks>
internal static class FlushRanks
{
    /// <summary>Computes the ranks of the registered models, by slot index; unused slots are 0.</summary>
    /// <param name="models">The registered models by slot index.</param>
    /// <returns>The rank of each slot.</returns>
    /// <exception cref="InvalidOperationException">A reference names an unregistered entity, or the references form a cycle.</exception>
    public static int[] Of(ReadOnlySpan<EntityModel?> models)
    {
        var slots = new Dictionary<Type, int>();
        var ranks = new int[models.Length];
        var done = new bool[models.Length];

        for (var index = 0; index < models.Length; index++)
        {
            if (models[index] is { } model)
            {
                slots[model.EntityType] = index;
            }
        }

        var registered = models.ToArray();

        for (var index = 0; index < registered.Length; index++)
        {
            if (registered[index] is not null)
            {
                RankOf(index, registered, slots, ranks, done, []);
            }
        }

        return ranks;
    }

    private static int RankOf(
        int index,
        EntityModel?[] models,
        Dictionary<Type, int> slots,
        int[] ranks,
        bool[] done,
        List<Type> path
    )
    {
        var model = models[index]!;

        if (done[index])
        {
            return ranks[index];
        }

        if (path.Contains(model.EntityType))
        {
            throw Cycle(path, model.EntityType);
        }

        path.Add(model.EntityType);

        var rank = 0;

        foreach (var reference in model.Shape.References)
        {
            var target = slots.TryGetValue(reference.Target, out var slot)
                ? slot
                : throw NotRegistered(model, reference.Target);

            rank = Math.Max(rank, 1 + RankOf(target, models, slots, ranks, done, path));
        }

        path.RemoveAt(path.Count - 1);
        ranks[index] = rank;
        done[index] = true;

        return rank;
    }

    private static InvalidOperationException NotRegistered(EntityModel owner, Type target) =>
        new(
            $"Entity '{owner.EntityName}' references '{target.FullName}', which has no mapping in this session factory. Register its mapping too."
        );

    private static InvalidOperationException Cycle(List<Type> path, Type again)
    {
        var start = path.IndexOf(again);
        var names = new List<string>();

        for (var index = start; index < path.Count; index++)
        {
            names.Add(path[index].FullName ?? path[index].Name);
        }

        names.Add(again.FullName ?? again.Name);

        return new InvalidOperationException(
            $"The many-to-one references form a cycle ({string.Join(" -> ", names)}), which a flush rank cannot order. Map the key as a plain field instead."
        );
    }
}
