using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Contexts;

namespace Torpor.Samples.Tests.Chores;

internal sealed partial class ChoreBoard
{
    internal sealed partial class ChoreRepository
    {
        [Query(
            "from c in Chores where c.Priority >= 2 && c.Urgent == true && c.State != ChoreState.Done && c.Notes == \"x\" select c"
        )]
        public partial ValueTask<IList<Chore>> PressingAndNoted();
    }
}
