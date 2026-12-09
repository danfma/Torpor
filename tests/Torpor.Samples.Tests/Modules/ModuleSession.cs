using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Testing.Publishing.Modules;

namespace Torpor.Samples.Tests.Modules;

/// <summary>A context over the tenant-owned scholarships of the academic module.</summary>
[Aggregate(typeof(Scholarship))]
internal sealed partial class ModuleSession
{
    internal sealed partial class ScholarshipRepository
    {
        public partial ValueTask<IList<Scholarship>> Titled(
            string title,
            CancellationToken cancellationToken = default
        );
    }
}
