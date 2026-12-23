using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.ManyToMany;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

public abstract partial class ManyToManyScenarios
{
    // TORP0092 tells a query that reads a collection to fetch it through an Association parameter.
    [Test]
    public async Task AQueryMethodFetchesAManyToManyThroughAnAssociationParameter()
    {
        await EnsureSchemaAsync();

        var (first, _, _, _) = await SeedCoursesAsync();

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var courses = new CourseShelf(session).Courses;
        var found = await courses.Titled("a", M2mCourseAssociations.Tags);
        var course = found.Single(c => c.Id == first);

        await Assert.That(LazyCollections.IsInitialized(course.Tags)).IsTrue();
        await Assert.That(Titles(course.Tags)).IsEqualTo("only,shared");
    }
}
