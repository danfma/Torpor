using System;
using System.Buffers;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

internal sealed partial class HierarchyStatelessWrites<
    TEntity,
    TId,
    TSnapshot,
    TPersistence,
    TOwnership
>
{
    /// <summary>
    /// The elements of a mixed call ordered by type tag and, within a tag, by their position in the
    /// call, so each group is one contiguous span with its lowest position first.
    /// </summary>
    private sealed class Buckets : TypeBuckets
    {
        private readonly HierarchyStatelessWrites<
            TEntity,
            TId,
            TSnapshot,
            TPersistence,
            TOwnership
        > _source;

        private readonly int _total;
        private readonly int[] _positions;
        private readonly TEntity[] _entities;

        private int _start;
        private int _end;
        private bool _foundStaleRow;

        public Buckets(
            HierarchyStatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership> source
        )
        {
            _source = source;
            _total = source.Count;
            _positions = ArrayPool<int>.Shared.Rent(_total);
            _entities = ArrayPool<TEntity>.Shared.Rent(_total);

            SortByTag();
        }

        public override int Count => _end - _start;

        public override PendingWrite First => WriteAt(0);

        public override bool FoundStaleRow => _foundStaleRow;

        private byte Tag => _source._tags![_positions[_start]];

        public override bool MoveNext()
        {
            if (_end == _total)
            {
                return false;
            }

            _start = _end;
            _foundStaleRow = false;

            var tag = Tag;

            do
            {
                _end++;
            } while (_end < _total && _source._tags![_positions[_end]] == tag);

            return true;
        }

        public override PendingWrite WriteAt(int position) =>
            _source.WriteAt(_positions[_start + position]) with
            {
                Source = this,
            };

        public override string PrepareWrite(
            in PendingWrite write,
            DbParameterCollection parameters,
            IParameterBinder binder
        ) => _source.PrepareWrite(write, parameters, binder);

        public override void VerifyAffected(in PendingWrite write, int affected)
        {
            if (_source.FoundNoRow(write.Kind, affected))
            {
                throw Stale(write.Index);
            }
        }

        public override bool ReturnsVersion(WriteKind kind) => _source.ReturnsVersion(kind);

        public override void VerifyReturnedVersion(
            in PendingWrite write,
            int affected,
            bool returned,
            uint version
        ) => _source.VerifyReturnedVersion(write, affected, returned, version);

        public override bool CanExecuteColumnArrayUpdate(DbDataSource dataSource) =>
            _source.CanExecuteColumnArrayUpdate(dataSource, Tag);

        public override void DisableColumnArrayUpdateFor(DbDataSource dataSource) =>
            _source.Writer.DisableColumnArrayUpdateFor(dataSource, Tag);

        public override ColumnSliceLease PrepareColumnArrayUpdate(
            DbCommand command,
            IColumnArrayBinder arrayBinder,
            IParameterBinder binder
        ) =>
            _source.PrepareSlices(
                Tag,
                _entities.AsSpan(_start, Count),
                command,
                arrayBinder,
                binder
            );

        public override void RecordColumnArrayReturnedVersion(int index, uint version) =>
            _source.RecordColumnArrayReturnedVersion(_positions[_start + index], version);

        public override Exception MissingColumnArrayVersion(int affected) =>
            _source.MissingColumnArrayVersion(affected);

        public override Exception StaleAt(int index) => Stale(_positions[_start + index]);

        public override void Dispose()
        {
            ArrayPool<int>.Shared.Return(_positions);
            ArrayPool<TEntity>.Shared.Return(_entities, clearArray: true);
        }

        private StaleObjectStateException Stale(int position)
        {
            _foundStaleRow = true;
            FirstStaleIndex = Math.Min(position, FirstStaleIndex ?? position);

            return _source.StaleExceptionAt(position);
        }

        // A counting sort over the 256 possible tags: stable, so positions stay ascending per tag.
        private void SortByTag()
        {
            var tags = _source._tags!;
            Span<int> next = stackalloc int[byte.MaxValue + 1];

            next.Clear();

            for (var position = 0; position < _total; position++)
            {
                next[tags[position]]++;
            }

            var offset = 0;

            for (var tag = 0; tag < next.Length; tag++)
            {
                var size = next[tag];

                next[tag] = offset;
                offset += size;
            }

            var elements = _source.Elements;

            for (var position = 0; position < _total; position++)
            {
                var slot = next[tags[position]]++;

                _positions[slot] = position;
                _entities[slot] = elements[position];
            }
        }
    }
}
