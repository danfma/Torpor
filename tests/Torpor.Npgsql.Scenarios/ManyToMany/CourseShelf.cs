using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Contexts;
using Torpor.Sessions.Associations;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

/// <summary>A context whose query fetches a many-to-many through its association (TORP0092's advice).</summary>
[Aggregate(typeof(M2mCourse), Property = "Courses", Repository = "CourseRepository")]
internal sealed partial class CourseShelf
{
    internal sealed partial class CourseRepository
    {
        [Query("from c in Courses where c.Title == title select c")]
        public partial ValueTask<IList<M2mCourse>> Titled(
            string title,
            Association<M2mCourse> fetched
        );
    }
}
