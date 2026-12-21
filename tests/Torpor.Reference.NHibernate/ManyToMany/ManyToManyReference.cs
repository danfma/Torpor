using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Exceptions;
using Npgsql;
using Torpor.NHibernateReference.Baskets;

namespace Torpor.NHibernateReference.ManyToMany;

/// <summary>
/// Pins observed NHibernate 5.7.1 many-to-many bag behavior for ADR-0035 Slice 1.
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

        var insertCourse = log.IndexOf("insert into", variant.CourseTable);
        var insertTag = log.IndexOf("insert into", variant.TagTable);
        var insertJoin = log.IndexOf("insert into", variant.JoinTable);

        await Assert.That(insertCourse).IsGreaterThanOrEqualTo(0);
        await Assert.That(insertTag).IsGreaterThan(insertCourse);
        await Assert.That(insertJoin).IsGreaterThan(insertTag);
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

        // NH 5.7.1 writes zero join rows from the inverse bag, yet still bumps the inverse
        // entity's version because Bag.OptimisticLock defaults to true on both sides.
        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, invCourseId))
            .IsEqualTo(0);
        await Assert.That(log.IndexOf("insert into", variant.JoinTable)).IsEqualTo(-1);
        await Assert.That(log.IndexOf("update", variant.TagTable)).IsGreaterThanOrEqualTo(0);
        await Assert
            .That(await database.IntColumnAsync(variant.TagTable, "version", invTagId))
            .IsEqualTo(2);
    }

    [Test]
    public async Task DeletingOwnerRemovesJoinRowsWithoutLoadingBag()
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

        var deleteJoin = log.IndexOf("delete", variant.JoinTable);
        var deleteCourse = log.IndexOf("delete", variant.CourseTable);

        await Assert.That(log.IndexOf("select", variant.JoinTable)).IsEqualTo(-1);
        await Assert.That(deleteJoin).IsGreaterThanOrEqualTo(0);
        await Assert.That(deleteCourse).IsGreaterThan(deleteJoin);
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

        var ex = Assert.Throws<GenericADOException>(() =>
        {
            using var session = log.Open(database.DefaultSessions);
            using var tx = session.BeginTransaction();
            var tag = session.Get<Tag>(tag1Id);
            log.Clear();
            session.Delete(tag);
            tx.Commit();
        });

        var pg = ex.InnerException as PostgresException;
        await Assert.That(pg?.SqlState).IsEqualTo("23503");
        await Assert.That(log.IndexOf("delete", variant.JoinTable)).IsEqualTo(-1);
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

        var newTagId = Guid.NewGuid();
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            _ = course.Tags.Count;
            var newTag = new Tag { Id = newTagId, Name = "added" };
            session.Save(newTag);

            log.Clear();
            course.Tags.Add(newTag);
            tx.Commit();

            await Assert.That(course.Version).IsEqualTo(2);
        }

        // NH 5.7.1 inserts the new tag first, updates the course version next, then recreates
        // the join bag (DELETE all + INSERT all).
        var insertTag = log.IndexOf("insert into", variant.TagTable);
        var updateCourse = log.IndexOf("update", variant.CourseTable);
        var deleteJoin = log.IndexOf("delete", variant.JoinTable);
        var insertJoin = log.IndexOf("insert into", variant.JoinTable);

        await Assert.That(insertTag).IsGreaterThanOrEqualTo(0);
        await Assert.That(updateCourse).IsGreaterThan(insertTag);
        await Assert.That(deleteJoin).IsGreaterThan(updateCourse);
        await Assert.That(insertJoin).IsGreaterThan(deleteJoin);
        await Assert
            .That(await database.IntColumnAsync(variant.CourseTable, "version", courseId))
            .IsEqualTo(2);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var toRemove = course.Tags.First(t => t.Id == newTagId);

            log.Clear();
            course.Tags.Remove(toRemove);
            tx.Commit();

            await Assert.That(course.Version).IsEqualTo(3);
        }

        await Assert
            .That(await database.IntColumnAsync(variant.CourseTable, "version", courseId))
            .IsEqualTo(3);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var tag = course.Tags.First(t => t.Id == tag1Id);

            log.Clear();
            course.Tags.Remove(tag);
            course.Tags.Add(tag);
            tx.Commit();

            await Assert.That(course.Version).IsEqualTo(4);
        }

        // Modifying the inverse side still bumps Tag.Version in NH 5.7.1.
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var tag = session.Get<Tag>(tag1Id);
            _ = tag.Courses.Count;
            var extraCourse = new Course { Id = Guid.NewGuid(), Title = "Extra" };
            session.Save(extraCourse);

            log.Clear();
            tag.Courses.Add(extraCourse);
            tx.Commit();

            await Assert.That(tag.Version).IsEqualTo(2);
            await Assert.That(log.IndexOf("update", variant.TagTable)).IsGreaterThanOrEqualTo(0);
        }

        var (nlCourseId, _, _) = await SeedCourseWithTagsAsync(database.NoOptLockSessions);
        using (var session = log.Open(database.NoOptLockSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(nlCourseId);
            _ = course.Tags.Count;
            var extraTag = new Tag { Id = Guid.NewGuid(), Name = "nolock" };
            session.Save(extraTag);

            log.Clear();
            course.Tags.Add(extraTag);
            tx.Commit();

            await Assert.That(course.Version).IsEqualTo(1);
            await Assert
                .That(log.IndexOf("update", CourseTagVariant.NoOptLock.CourseTable))
                .IsEqualTo(-1);
        }
    }

    [Test]
    public async Task DuplicateTargetsInBagWithAndWithoutPrimaryKey()
    {
        var defaultVariant = CourseTagVariant.Default;
        await Assert.That(await database.HasPrimaryKeyAsync(defaultVariant.JoinTable)).IsFalse();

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

        await Assert
            .That(await database.JoinRowCountAsync(defaultVariant.JoinTable, courseId))
            .IsEqualTo(2);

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

        await Assert
            .That(await database.JoinRowCountAsync(defaultVariant.JoinTable, courseId))
            .IsEqualTo(3);
        await Assert
            .That(log.IndexOf("delete", defaultVariant.JoinTable))
            .IsGreaterThanOrEqualTo(0);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var firstDup = course.Tags.First(t => t.Id == tag1Id);

            log.Clear();
            course.Tags.Remove(firstDup);
            tx.Commit();
        }

        await Assert
            .That(await database.JoinRowCountAsync(defaultVariant.JoinTable, courseId))
            .IsEqualTo(2);
        await Assert
            .That(log.IndexOf("delete", defaultVariant.JoinTable))
            .IsGreaterThanOrEqualTo(0);

        var ex = Assert.Throws<GenericADOException>(() =>
        {
            using var session = database.PrimaryKeySessions.OpenSession();
            using var tx = session.BeginTransaction();
            var tag = new Tag { Id = Guid.NewGuid(), Name = "pk-dup" };
            var course = new Course { Id = Guid.NewGuid(), Title = "PkDup" };
            course.Tags.Add(tag);
            course.Tags.Add(tag);
            session.Save(course);
            tx.Commit();
        });

        var pg = ex.InnerException as PostgresException;
        await Assert.That(pg?.SqlState).IsEqualTo("23505");
    }

    [Test]
    public async Task UnloadedAddLoadsBagAndConcurrentExternalDeleteSucceeds()
    {
        var variant = CourseTagVariant.Default;
        var (courseId, tag1Id, _) = await SeedCourseWithTagsAsync(database.DefaultSessions);
        var log = new StatementLog();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var newTag = new Tag { Id = Guid.NewGuid(), Name = "unloaded-add" };
            session.Save(newTag);

            log.Clear();
            course.Tags.Add(newTag);
            await Assert.That(NHibernateUtil.IsInitialized(course.Tags)).IsTrue();
            tx.Commit();

            await Assert.That(log.IndexOf("select", variant.JoinTable)).IsGreaterThanOrEqualTo(0);
        }

        // NH 5.7.1 replaces the bag with DELETE WHERE course_id = ? + INSERT, so an externally
        // deleted join row does not raise StaleStateException.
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
            tx.Commit();

            await Assert.That(log.IndexOf("delete", variant.JoinTable)).IsGreaterThanOrEqualTo(0);
            await Assert
                .That(log.Statements[log.IndexOf("delete", variant.JoinTable)])
                .DoesNotContain("tag_id");
        }
    }
}
