using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Npgsql;
using Torpor.NHibernateReference.Baskets;

namespace Torpor.NHibernateReference.ManyToMany;

/// <summary>
/// Empirical observations of NHibernate 5.7.1 many-to-many bag behavior for ADR-0035 Slice 1.
/// </summary>
[ClassDataSource<ManyToManyDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ManyToManyReference(ManyToManyDatabase database)
{
    private static async Task<(Guid CourseId, Guid Tag1Id, Guid Tag2Id)> SeedCourseWithTagsAsync(
        ISessionFactory factory
    )
    {
        var courseId = Guid.NewGuid();
        var tag1Id = Guid.NewGuid();
        var tag2Id = Guid.NewGuid();

        using var session = factory.OpenSession();
        using var tx = session.BeginTransaction();

        var tag1 = new Tag { Id = tag1Id, Name = "dotnet" };
        var tag2 = new Tag { Id = tag2Id, Name = "postgres" };
        var course = new Course { Id = courseId, Title = "Torpor" };
        course.Tags.Add(tag1);
        course.Tags.Add(tag2);

        session.Save(course);
        tx.Commit();

        await Task.CompletedTask;
        return (courseId, tag1Id, tag2Id);
    }

    [Test]
    public async Task OwningWriteOrderVsInverseOnlyWrite()
    {
        var variant = CourseTagVariant.Default;
        var courseId = Guid.NewGuid();
        var tagId = Guid.NewGuid();
        var log = new StatementLog();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = new Course { Id = courseId, Title = "Owning" };
            var tag = new Tag { Id = tagId, Name = "TagA" };
            course.Tags.Add(tag);
            session.Save(course);
            tx.Commit();
        }

        Console.WriteLine($"NH-M2M owning insert SQL: {string.Join(" | ", log.Statements)}");
        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, courseId))
            .IsEqualTo(1);

        var invCourseId = Guid.NewGuid();
        var invTagId = Guid.NewGuid();
        log.Clear();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = new Course { Id = invCourseId, Title = "InverseOnly" };
            var tag = new Tag { Id = invTagId, Name = "TagB" };
            session.Save(course);
            session.Save(tag);
            tag.Courses.Add(course);
            tx.Commit();
        }

        Console.WriteLine($"NH-M2M inverse-only SQL: {string.Join(" | ", log.Statements)}");
        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, invCourseId))
            .IsEqualTo(0);
    }

    [Test]
    public async Task DeletingOwnerRemovesJoinRowsAndOrderObservation()
    {
        var variant = CourseTagVariant.Default;
        var (courseId, tag1Id, _) = await SeedCourseWithTagsAsync(database.DefaultSessions);
        var log = new StatementLog();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            await Assert.That(NHibernateUtil.IsInitialized(course.Tags)).IsFalse();

            log.Clear();
            session.Delete(course);
            tx.Commit();
        }

        Console.WriteLine($"NH-M2M delete owner SQL: {string.Join(" | ", log.Statements)}");
        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, courseId))
            .IsEqualTo(0);
        await Assert.That(await database.RowExistsAsync(variant.CourseTable, courseId)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.TagTable, tag1Id)).IsTrue();
    }

    [Test]
    public async Task DeletingInverseTargetWithExistingJoinRowsFailsWithFkViolation()
    {
        var variant = CourseTagVariant.Default;
        var (courseId, tag1Id, _) = await SeedCourseWithTagsAsync(database.DefaultSessions);
        var log = new StatementLog();

        try
        {
            using var session = log.Open(database.DefaultSessions);
            using var tx = session.BeginTransaction();
            var tag = session.Get<Tag>(tag1Id);
            log.Clear();
            session.Delete(tag);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M delete inverse target => succeeded; SQL={string.Join(" | ", log.Statements)}"
            );
        }
        catch (Exception ex)
        {
            var pg = ex.InnerException as PostgresException;
            Console.WriteLine(
                $"NH-M2M delete inverse target => threw {ex.GetType().FullName}; inner={pg?.GetType().Name}({pg?.SqlState}); SQL={string.Join(" | ", log.Statements)}"
            );
        }

        await Assert.That(await database.RowExistsAsync(variant.TagTable, tag1Id)).IsTrue();
        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, courseId))
            .IsEqualTo(2);
    }

    [Test]
    public async Task OwnerVersionBumpOnOwningAndInverseChanges()
    {
        var variant = CourseTagVariant.Default;
        var (courseId, tag1Id, _) = await SeedCourseWithTagsAsync(database.DefaultSessions);
        var log = new StatementLog();

        // Add on owning side
        var newTagId = Guid.NewGuid();
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            _ = course.Tags.Count;
            var initialVersion = course.Version;
            var newTag = new Tag { Id = newTagId, Name = "added" };
            session.Save(newTag);

            log.Clear();
            course.Tags.Add(newTag);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M owner add: memVersion {initialVersion} -> {course.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        var dbAfterAdd = await database.IntColumnAsync(variant.CourseTable, "version", courseId);
        Console.WriteLine($"NH-M2M owner add: dbVersion={dbAfterAdd}");

        // Remove on owning side
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var toRemove = course.Tags.First(t => t.Id == newTagId);
            var before = course.Version;

            log.Clear();
            course.Tags.Remove(toRemove);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M owner remove: memVersion {before} -> {course.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        var dbAfterRemove = await database.IntColumnAsync(variant.CourseTable, "version", courseId);
        Console.WriteLine($"NH-M2M owner remove: dbVersion={dbAfterRemove}");

        // Remove and re-add same tag on owning side
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var tag = course.Tags.First(t => t.Id == tag1Id);
            var before = course.Version;

            log.Clear();
            course.Tags.Remove(tag);
            course.Tags.Add(tag);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M owner remove+readd: memVersion {before} -> {course.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        // Modify inverse side
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var tag = session.Get<Tag>(tag1Id);
            _ = tag.Courses.Count;
            var before = tag.Version;
            var extraCourse = new Course { Id = Guid.NewGuid(), Title = "Extra" };
            session.Save(extraCourse);

            log.Clear();
            tag.Courses.Add(extraCourse);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M inverse add: memVersion {before} -> {tag.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        // OptimisticLock(false) variant
        var (nlCourseId, _, _) = await SeedCourseWithTagsAsync(database.NoOptLockSessions);
        using (var session = log.Open(database.NoOptLockSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(nlCourseId);
            _ = course.Tags.Count;
            var before = course.Version;
            var extraTag = new Tag { Id = Guid.NewGuid(), Name = "nolock" };
            session.Save(extraTag);

            log.Clear();
            course.Tags.Add(extraTag);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M OptimisticLock(false) add: memVersion {before} -> {course.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
    }

    [Test]
    public async Task DuplicateTargetsInBagWithAndWithoutPrimaryKey()
    {
        var defaultVariant = CourseTagVariant.Default;
        var hasPk = await database.HasPrimaryKeyAsync(defaultVariant.JoinTable);
        Console.WriteLine($"NH-M2M default SchemaExport join table has PK: {hasPk}");

        var courseId = Guid.NewGuid();
        var tag1Id = Guid.NewGuid();
        var tag2Id = Guid.NewGuid();
        var log = new StatementLog();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var tag1 = new Tag { Id = tag1Id, Name = "dup" };
            var course = new Course { Id = courseId, Title = "DupCourse" };
            course.Tags.Add(tag1);
            course.Tags.Add(tag1);
            session.Save(course);
            tx.Commit();
        }

        var countAfterDupInsert = await database.JoinRowCountAsync(
            defaultVariant.JoinTable,
            courseId
        );
        Console.WriteLine(
            $"NH-M2M dup insert count={countAfterDupInsert}; SQL={string.Join(" | ", log.Statements)}"
        );

        // Add another tag to a loaded bag holding duplicates
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var tag2 = new Tag { Id = tag2Id, Name = "other" };
            session.Save(tag2);
            _ = course.Tags.Count;

            log.Clear();
            course.Tags.Add(tag2);
            tx.Commit();
        }

        var countAfterAdd = await database.JoinRowCountAsync(defaultVariant.JoinTable, courseId);
        Console.WriteLine(
            $"NH-M2M dup load+add count={countAfterAdd}; SQL={string.Join(" | ", log.Statements)}"
        );

        // Remove one duplicate
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var firstDup = course.Tags.First(t => t.Id == tag1Id);

            log.Clear();
            course.Tags.Remove(firstDup);
            tx.Commit();
        }

        var countAfterRemoveOne = await database.JoinRowCountAsync(
            defaultVariant.JoinTable,
            courseId
        );
        Console.WriteLine(
            $"NH-M2M dup remove one count={countAfterRemoveOne}; SQL={string.Join(" | ", log.Statements)}"
        );

        // Primary-keyed join table rejects duplicate insert
        try
        {
            using var session = database.PrimaryKeySessions.OpenSession();
            using var tx = session.BeginTransaction();
            var tag = new Tag { Id = Guid.NewGuid(), Name = "pk-dup" };
            var course = new Course { Id = Guid.NewGuid(), Title = "PkDup" };
            course.Tags.Add(tag);
            course.Tags.Add(tag);
            session.Save(course);
            tx.Commit();
            Console.WriteLine("NH-M2M pk dup insert => unexpectedly succeeded");
        }
        catch (Exception ex)
        {
            var pg = ex.InnerException as PostgresException;
            Console.WriteLine(
                $"NH-M2M pk dup insert => threw {ex.GetType().FullName}; inner={pg?.GetType().Name}({pg?.SqlState})"
            );
        }
    }

    [Test]
    public async Task UnloadedAddAndConcurrentJoinDeleteRowCheckObservations()
    {
        var variant = CourseTagVariant.Default;
        var (courseId, tag1Id, _) = await SeedCourseWithTagsAsync(database.DefaultSessions);
        var log = new StatementLog();

        // Add on unloaded owning bag
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var newTag = new Tag { Id = Guid.NewGuid(), Name = "unloaded-add" };
            session.Save(newTag);

            log.Clear();
            course.Tags.Add(newTag);
            var initializedAfterAdd = NHibernateUtil.IsInitialized(course.Tags);
            tx.Commit();

            Console.WriteLine(
                $"NH-M2M unloaded add: initializedAfterAdd={initializedAfterAdd}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        // Concurrent external delete of one join row before owning bag removes it
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var toRemove = course.Tags.First(t => t.Id == tag1Id);

            await database.ExecuteAsync(
                $"DELETE FROM {variant.JoinTable} WHERE course_id = $1 AND tag_id = $2",
                courseId,
                tag1Id
            );

            log.Clear();
            course.Tags.Remove(toRemove);

            try
            {
                tx.Commit();
                Console.WriteLine(
                    $"NH-M2M concurrent join delete => succeeded; SQL={string.Join(" | ", log.Statements)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-M2M concurrent join delete => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", log.Statements)}"
                );
            }
        }
    }
}
