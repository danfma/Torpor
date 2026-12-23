using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Npgsql.Scenarios.Contexts;

/// <summary>
/// A context over the tenant-owned folders, with both names of its repository chosen by the
/// attribute.
/// </summary>
[Aggregate(typeof(TenantFolder), Property = "Folders", Repository = "FolderRepository")]
internal sealed partial class TenantLibrary
{
    internal sealed partial class FolderRepository
    {
        public partial ValueTask<IList<TenantFolder>> Titled(
            string title,
            CancellationToken cancellationToken = default
        );

        [Query("from f in Folders where f.Title == title || titles.Contains(f.Title) select f")]
        public partial ValueTask<IList<TenantFolder>> Among(string title, string[] titles);

        public partial ValueTask<long> CountTitled(
            string title,
            CancellationToken cancellationToken = default
        );
    }
}
