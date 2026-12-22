using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The flush rank of every entity type, from the graph of its many-to-one references (ADR-0008,
/// Decision 6) and of the key-owning collections whose child it is (ADR-0019, Decision 3): <c>0</c>
/// for a type that references nothing and has no owner, otherwise <c>1 + max</c> of the ranks of its
/// targets and of the owners of its key-owning collections. A flush inserts and updates in ascending rank and deletes in descending rank, so a
/// parent is inserted before the children that reference it and deleted after them.
/// </summary>
/// <remarks>
/// A rank orders types, so a self-reference or a cycle has no rank: the generator rejects them at
/// build time (TORP0031) and this is the guard for a catalog built by hand or from another version.
/// A table-per-hierarchy has one rank, its root's, so an edge between two of its types is a cycle
/// (ADR-0034, §4.2).
/// </remarks>
internal static class FlushRanks
{
    /// <summary>Computes the ranks of the registered models, by slot index; unused slots are 0.</summary>
    /// <param name="models">The registered models by slot index.</param>
    /// <param name="roots">The hierarchies; a subtype ranks as its root (ADR-0034, §4.2).</param>
    /// <returns>The rank of each slot.</returns>
    /// <exception cref="InvalidOperationException">A reference names an unregistered entity, or the references form a cycle.</exception>
    public static int[] Of(ReadOnlySpan<EntityModel?> models, HierarchyRoots roots) =>
        new Walk(models, roots).RankAll();

    /// <summary>One depth-first walk over the references: the models, the slot of each type and what is ranked so far.</summary>
    private sealed class Walk
    {
        private readonly EntityModel?[] _models;
        private readonly HierarchyRoots _roots;
        private readonly Dictionary<Type, int> _slots = [];
        private readonly Dictionary<Type, List<OwnerDependency>> _owners = [];
        private readonly int[] _ranks;
        private readonly bool[] _done;
        private readonly List<Type> _path = [];

        // The edge that leaves each type of the path, described when it involves a subtype.
        private readonly List<string?> _through = [];

        public Walk(ReadOnlySpan<EntityModel?> models, HierarchyRoots roots)
        {
            _roots = roots;
            _models = models.ToArray();
            _ranks = new int[models.Length];
            _done = new bool[models.Length];

            for (var index = 0; index < _models.Length; index++)
            {
                if (_models[index] is { } model)
                {
                    _slots[model.EntityType] = index;
                }
            }

            foreach (var owner in _models)
            {
                if (owner is not null)
                {
                    IndexOwners(owner);
                }
            }
        }

        /// <summary>Remembers the owner of each key-owning collection against its child, which ranks above it.</summary>
        private void IndexOwners(EntityModel owner)
        {
            foreach (var edge in owner.Associations.OneToMany)
            {
                if (!edge.OwnsKey)
                {
                    continue;
                }

                var child = _roots.RootOf(edge.Child);

                if (!_owners.TryGetValue(child, out var owners))
                {
                    _owners[child] = owners = [];
                }

                var through = SubtypeEdge(
                    owner.EntityType,
                    edge.Field.EntityType,
                    "owns the key of",
                    edge.Child
                );

                owners.Add(new OwnerDependency(owner.EntityType, through));
            }
        }

        public int[] RankAll()
        {
            for (var index = 0; index < _models.Length; index++)
            {
                if (_models[index] is not null)
                {
                    RankOf(index);
                }
            }

            return _ranks;
        }

        private int RankOf(int index)
        {
            var model = _models[index]!;

            if (_done[index])
            {
                return _ranks[index];
            }

            if (_path.Contains(model.EntityType))
            {
                throw Cycle(model.EntityType);
            }

            _path.Add(model.EntityType);

            var rank = 0;

            foreach (var edge in model.Associations.ManyToOne)
            {
                var target = _slots.TryGetValue(_roots.RootOf(edge.Target), out var slot)
                    ? slot
                    : throw NotRegistered(model, edge.Target);

                var through = SubtypeEdge(
                    model.EntityType,
                    edge.DeclaringType ?? model.EntityType,
                    "references",
                    edge.Target
                );

                rank = Math.Max(rank, RankPast(target, through));
            }

            if (_owners.TryGetValue(model.EntityType, out var owners))
            {
                foreach (var (owner, through) in owners)
                {
                    rank = Math.Max(rank, RankPast(_slots[owner], through));
                }
            }

            _path.RemoveAt(_path.Count - 1);
            _ranks[index] = rank;
            _done[index] = true;

            return rank;
        }

        /// <summary>One past the rank of a type the current one depends on, through an edge.</summary>
        private int RankPast(int index, string? through)
        {
            _through.Add(through);

            var rank = 1 + RankOf(index);

            _through.RemoveAt(_through.Count - 1);

            return rank;
        }

        /// <summary>
        /// Describes an edge that a subtype declares or that points at one: the path names only
        /// roots, so without it a cycle between subtypes would read as a root on its own.
        /// </summary>
        private string? SubtypeEdge(Type entity, Type declaring, string verb, Type target) =>
            declaring == entity && _roots.RootOf(target) == target
                ? null
                : $"{declaring.FullName ?? declaring.Name} {verb} {target.FullName ?? target.Name}";

        private InvalidOperationException Cycle(Type again)
        {
            var start = _path.IndexOf(again);
            var names = new List<string>();
            var edges = new List<string>();

            for (var index = start; index < _path.Count; index++)
            {
                names.Add(_path[index].FullName ?? _path[index].Name);

                if (_through[index] is { } edge)
                {
                    edges.Add(edge);
                }
            }

            names.Add(again.FullName ?? again.Name);

            var through = edges.Count == 0 ? "" : $", where {string.Join(" and ", edges)}";

            return new InvalidOperationException(
                $"The many-to-one references and key-owning collections form a cycle ({string.Join(" -> ", names)}{through}), which a flush rank cannot order. Map the key of a reference as a plain field instead."
            );
        }
    }

    private readonly record struct OwnerDependency(Type Owner, string? Through);

    private static InvalidOperationException NotRegistered(EntityModel owner, Type target) =>
        new(
            $"Entity '{owner.EntityName}' references '{target.FullName}', which has no mapping in this session factory. Register its mapping too."
        );
}
