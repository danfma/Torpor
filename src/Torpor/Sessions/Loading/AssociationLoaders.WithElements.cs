using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <content>The loaders of an entity that also has element collections.</content>
public partial class AssociationLoaders
{
    /// <summary>
    /// Keeps element-collection storage off the base <see cref="AssociationLoaders"/> so entities
    /// without element collections pay zero extra bytes per session (ADR-0032, ADR-0036).
    /// </summary>
    private sealed class WithElements(
        ILoaderSession? session,
        Type owner,
        EntityAssociations associations,
        CollectionSupport? support
    ) : AssociationLoaders(session, owner, associations, support)
    {
        private readonly object?[] _elementCollections = new object?[
            associations.ElementCollections.Length
        ];

        private ElementCollectionWriteSource? _elementWrites;

        internal override bool HasCollections => true;

        internal override ElementCollectionWriteSource? ElementWrites => _elementWrites;

        internal override void AttachElementWrites(ElementCollectionWriteSource source) =>
            _elementWrites = source;

        public override ElementCollectionLoader<TElement> ElementCollection<TElement>(int index) =>
            IsStateless
                ? StatelessElementCollectionIn<TElement>(index)
                : ElementCollectionOf<TElement>(index);

        internal override FetchedAssociation FetchElement<TElement>(int index) =>
            ElementCollectionOf<TElement>(index).Fetch();

        internal override StatelessElementCollectionLoader<TElement> StatelessElementCollection<TElement>(
            int index
        )
        {
            if (!IsStateless)
            {
                throw _session is not null
                    ? new InvalidOperationException(
                        $"The association loaders of entity '{_owner.FullName}' belong to a tracked session, not a stateless session."
                    )
                    : NoElementCollection(index);
            }

            return StatelessElementCollectionIn<TElement>(index);
        }

        internal override bool HoldsElement(int index, object loader) =>
            (uint)index < (uint)_elementCollections.Length
            && ReferenceEquals(_elementCollections[index], loader);

        internal override void RemapMarks(int[] map, int count)
        {
            base.RemapMarks(map, count);

            foreach (var collection in _elementCollections)
            {
                if (collection is IBatchMark mark)
                {
                    mark.Remap(map, count);
                }
            }
        }

        internal override void SessionCleared()
        {
            base.SessionCleared();

            foreach (var collection in _elementCollections)
            {
                if (collection is ISessionClearListener listener)
                {
                    listener.SessionCleared();
                }
            }
        }

        internal override void ResetMarks()
        {
            base.ResetMarks();

            foreach (var collection in _elementCollections)
            {
                if (collection is IBatchMark mark)
                {
                    mark.Reset();
                }
            }
        }

        private StatelessElementCollectionLoader<TElement> StatelessElementCollectionIn<TElement>(
            int index
        )
        {
            if ((uint)index >= (uint)_elementCollections.Length || _support is not { } support)
            {
                throw NoElementCollection(index);
            }

            return _elementCollections[index] switch
            {
                null => CreateStatelessElementCollection<TElement>(support, index),
                StatelessElementCollectionLoader<TElement> loader => loader,
                var other => throw WrongElementType<TElement>(index, other),
            };
        }

        private SessionElementCollectionLoader<TElement> ElementCollectionOf<TElement>(int index)
        {
            if (
                _session is not IElementCollectionSource source
                || _support is not { } support
                || (uint)index >= (uint)_elementCollections.Length
            )
            {
                throw NoElementCollection(index);
            }

            return _elementCollections[index] switch
            {
                null => CreateElementCollection<TElement>(source, support, index),
                SessionElementCollectionLoader<TElement> loader => loader,
                var other => throw WrongElementType<TElement>(index, other),
            };
        }

        private StatelessElementCollectionLoader<TElement> CreateStatelessElementCollection<TElement>(
            CollectionSupport support,
            int index
        )
        {
            EnsureElementEdgeFor<TElement>(index);

            var loader = new StatelessElementCollectionLoader<TElement>(
                _owner,
                _associations,
                support,
                index
            );

            _elementCollections[index] = loader;

            return loader;
        }

        private SessionElementCollectionLoader<TElement> CreateElementCollection<TElement>(
            IElementCollectionSource source,
            CollectionSupport support,
            int index
        )
        {
            EnsureElementEdgeFor<TElement>(index);

            var loader = new SessionElementCollectionLoader<TElement>(
                source,
                _owner,
                _associations.ElementCollections[index],
                support,
                index,
                _owners
            );

            _elementCollections[index] = loader;

            return loader;
        }

        private void EnsureElementEdgeFor<TElement>(int index)
        {
            var edge = _associations.ElementCollections[index];

            if (edge.ElementType != typeof(TElement))
            {
                throw WrongElementType<TElement>(index, edge.ElementType);
            }
        }

        private InvalidOperationException WrongElementType<TElement>(int index, object existing) =>
            new(
                $"The element collection at index {index} of entity '{_owner.FullName}' is declared for '{existing}', "
                    + $"but '{typeof(TElement)}' was asked for: the persistence names a different element type than the mapping."
            );
    }
}
