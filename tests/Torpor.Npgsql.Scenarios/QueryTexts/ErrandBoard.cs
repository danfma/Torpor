using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Sessions.Queries;

namespace Torpor.Npgsql.Scenarios.QueryTexts;

/// <summary>A context over the errands whose queries are written as text (ADR-0023, slice 3).</summary>
[Aggregate(typeof(Errand))]
internal sealed partial class ErrandBoard
{
    internal sealed partial class ErrandRepository
    {
        [Query("from e in Errands where ids.Contains(e.Id) orderby e.Code select e.Code")]
        public partial ValueTask<IList<ErrandCode>> CodesOf(Guid[] ids);

        [Query("from e in Errands where ids.Contains(e.Id) orderby e.Code select e.Runner")]
        public partial ValueTask<IList<Guid?>> RunnersOf(Guid[] ids);

        [Query("from e in Errands where e.Code == code select e.Id")]
        public partial ValueTask<Guid> IdOf(ErrandCode code);

        [Query("from e in Errands where e.Code == code select e.Runner")]
        public partial ValueTask<Guid?> RunnerOf(ErrandCode code);

        [Query(
            "from e in Errands where ids.Contains(e.Id) orderby e.Code select new ErrandCard(e.Code, e.Runner)"
        )]
        public partial ValueTask<IList<ErrandCard>> CardsOf(Guid[] ids);

        /// <summary>A signature query with a page: no order, so only a page of every row is stable.</summary>
        public partial ValueTask<IList<Errand>> RunBy(Guid runner, Page page);

        [Query("from e in Errands where codes.Contains(e.Code) orderby e.Code select e")]
        public partial ValueTask<IList<Errand>> PageAmongCodes(
            IReadOnlyList<ErrandCode> codes,
            Page page
        );

        [Query("from e in Errands where codes.Contains(e.Code) orderby e.Code select e.Code")]
        public partial ValueTask<IList<ErrandCode>> PageOfCodes(
            IReadOnlyList<ErrandCode> codes,
            Page page
        );

        [Query(
            "from e in Errands where ids.Contains(e.Id) && coalesce(e.Runner, nobody) == nobody orderby e.Code select e.Code"
        )]
        public partial ValueTask<IList<ErrandCode>> CodesNotRun(Guid[] ids, Guid nobody);

        [Query("from e in Errands where e.Code == code select e")]
        public partial ValueTask<Errand?> Coded(ErrandCode code);

        [Query("from e in Errands where codes.Contains(e.Code) orderby e.Code descending select e")]
        public partial ValueTask<IList<Errand>> AmongCodes(IReadOnlyList<ErrandCode> codes);

#pragma warning disable TORP0230 // The scenario reads the rows the warning speaks of.
        [Query("from e in Errands where ids.Contains(e.Id) && e.Runner != runner select e")]
        public partial ValueTask<IList<Errand>> NotRunBy(Guid[] ids, Guid runner);
#pragma warning restore TORP0230

        [Query(
            "from e in Errands where ids.Contains(e.Id) && (e.Runner != runner || e.Runner == null) select e"
        )]
        public partial ValueTask<IList<Errand>> NotRunByOrUnassigned(Guid[] ids, Guid runner);

        [Query(
            "from e in Errands where ids.Contains(e.Id) && (e.Runner != runner && e.Runner != null) select e"
        )]
        public partial ValueTask<IList<Errand>> AssignedButNotRunBy(Guid[] ids, Guid runner);

#pragma warning disable TORP0230 // The scenario reads the rows the warning speaks of.
        [Query("from e in Errands where ids.Contains(e.Id) && !(e.Runner == runner) select e")]
        public partial ValueTask<IList<Errand>> NegatedRunner(Guid[] ids, Guid runner);
#pragma warning restore TORP0230

        [Query(
            "from e in Errands where ids.Contains(e.Id) && !(e.Runner == runner && e.Runner != null) select e"
        )]
        public partial ValueTask<IList<Errand>> NegatedRunnerOrUnassigned(Guid[] ids, Guid runner);

        [Query(
            "from e in Errands where ids.Contains(e.Id) && !(e.Runner == runner || e.Runner == null) select e"
        )]
        public partial ValueTask<IList<Errand>> NegatedRunnerAssigned(Guid[] ids, Guid runner);

#pragma warning disable TORP0230 // The scenario reads the rows the warning speaks of.
        [Query(
            "from e in Errands where ids.Contains(e.Id) && !(e.Code == code || e.Runner == runner) select e"
        )]
        public partial ValueTask<IList<Errand>> NeitherCodedNorRunBy(
            Guid[] ids,
            ErrandCode code,
            Guid runner
        );
#pragma warning restore TORP0230

        [Query(
            "from e in Errands where ids.Contains(e.Id) && !(e.Code == code || (e.Runner == runner && e.Runner != null)) select e"
        )]
        public partial ValueTask<IList<Errand>> NeitherCodedNorRunByOrUnassigned(
            Guid[] ids,
            ErrandCode code,
            Guid runner
        );

        [Query(
            "from e in Errands where ids.Contains(e.Id) && !(e.Code == code || (e.Runner == runner || e.Runner == null)) select e"
        )]
        public partial ValueTask<IList<Errand>> NeitherCodedNorRunByAssigned(
            Guid[] ids,
            ErrandCode code,
            Guid runner
        );

#pragma warning disable TORP0230 // The scenario reads the rows the warning speaks of.
        [Query(
            "from e in Errands where ids.Contains(e.Id) && (e.Runner != runner || !(e.Runner == null)) select e"
        )]
        public partial ValueTask<IList<Errand>> NotRunByOrRun(Guid[] ids, Guid runner);
#pragma warning restore TORP0230

        [Query(
            "from e in Errands where ids.Contains(e.Id) && ((e.Runner != runner || e.Runner == null) || !(e.Runner == null)) select e"
        )]
        public partial ValueTask<IList<Errand>> NotRunByOrRunKeepingUnassigned(
            Guid[] ids,
            Guid runner
        );

        [Query(
            "from e in Errands where ids.Contains(e.Id) && ((e.Runner != runner && e.Runner != null) || !(e.Runner == null)) select e"
        )]
        public partial ValueTask<IList<Errand>> NotRunByOrRunAssigned(Guid[] ids, Guid runner);

        [Query(
            "from e in Errands where ids.Contains(e.Id) && e.Runner != runner && e.Runner == other select e"
        )]
        public partial ValueTask<IList<Errand>> RunByTheOther(Guid[] ids, Guid runner, Guid other);

        [Query("from e in Errands where ids.Contains(e.Id) && e.Runner == null select e")]
        public partial ValueTask<long> CountUnassigned(Guid[] ids);
    }
}
