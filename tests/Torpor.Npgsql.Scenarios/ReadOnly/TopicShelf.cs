using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Npgsql.Scenarios.Topics;

namespace Torpor.Npgsql.Scenarios.ReadOnly;

/// <summary>A context whose <c>[Sql]</c> listing reads its topics read-only (ADR-0032, Decision 1).</summary>
[Aggregate(typeof(Topic))]
internal sealed partial class TopicShelf
{
    internal sealed partial class TopicRepository
    {
        /// <summary>Lists the topics of a title, read-only whatever the session's default.</summary>
        [Sql("SELECT {t.*} FROM {Topic t} WHERE {t.Title} = :title", ReadOnly = true)]
        public partial ValueTask<IList<Topic>> Titled(
            string title,
            CancellationToken cancellationToken = default
        );
    }
}
