using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading.Tasks;
using Torpor.Contexts;

namespace Torpor.Samples.Tests.Chores;

/// <summary>A context with a <c>[Query]</c> method of every form the language accepts (ADR-0023, slice 3).</summary>
[Aggregate(typeof(Chore))]
internal sealed partial class ChoreBoard
{
    internal sealed partial class ChoreRepository
    {
        [Query("from c in Chores where c.Priority == value select c")]
        public partial ValueTask<IList<Chore>> Equal(int value);

        [Query("from c in Chores where c.Priority != value select c")]
        public partial ValueTask<IList<Chore>> Unequal(int value);

        [Query("from c in Chores where c.Priority < value select c")]
        public partial ValueTask<IList<Chore>> Below(int value);

        [Query("from c in Chores where c.Priority <= value select c")]
        public partial ValueTask<IList<Chore>> AtMost(int value);

        [Query("from c in Chores where c.Priority > value select c")]
        public partial ValueTask<IList<Chore>> Above(int value);

        [Query("from c in Chores where c.Priority >= value select c")]
        public partial ValueTask<IList<Chore>> AtLeast(int value);

        [Query("from c in Chores where value < c.Priority && value >= c.Priority select c")]
        public partial ValueTask<IList<Chore>> Mirrored(int value);

        [Query("from c in Chores where c.Code == code && c.State == state select c")]
        public partial ValueTask<IList<Chore>> Coded(ChoreCode code, ChoreState state);

        [Query(
            "from c in Chores where c.Priority == a || c.Priority == b && c.Urgent == urgent select c"
        )]
        public partial ValueTask<IList<Chore>> Precedence(int a, int b, bool urgent);

        [Query(
            "from c in Chores where (c.Priority == a || c.Priority == b) && !(c.Urgent == urgent) select c"
        )]
        public partial ValueTask<IList<Chore>> Grouped(int a, int b, bool urgent);

        [Query("from c in Chores where c.Notes == null || null != c.Notes select c")]
        public partial ValueTask<IList<Chore>> Noted();

        [Query("from c in Chores where codes.Contains(c.Code) select c")]
        public partial ValueTask<IList<Chore>> AmongArray(ChoreCode[] codes);

        [Query("from c in Chores where codes.Contains(c.Code) select c")]
        public partial ValueTask<IList<Chore>> AmongList(IReadOnlyList<ChoreCode> codes);

        [Query(
            "from c in Chores where !codes.Contains(c.Code) && !codes.Contains(c.Code) select c"
        )]
        public partial ValueTask<IList<Chore>> OutsideTwice(IEnumerable<ChoreCode> codes);

        [Query("from c in Chores where !codes.Contains(c.Code) select c")]
        public partial ValueTask<IList<Chore>> OutsideImmutable(ImmutableArray<ChoreCode> codes);

        [Query("from c in Chores where c.Priority > low where c.Priority < high select c")]
        public partial ValueTask<IList<Chore>> Between(int low, int high);

        [Query(
            "from c in Chores orderby c.State, c.Priority descending, c.Code ascending select c"
        )]
        public partial ValueTask<IList<Chore>> Ordered();

        [Query("from c in Chores where c.Priority > value orderby c.Code select c")]
        public partial ValueTask<long> CountAbove(int value);

        [Query("from c in Chores where c.Priority > value select c")]
        public partial ValueTask<bool> AnyAbove(int value);

        [Query("from c in Chores where c.Id == id select c")]
        public partial ValueTask<Chore?> Find(Guid id);
    }
}
