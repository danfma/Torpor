using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Exceptions;
using Npgsql;
using Torpor.NHibernateReference.Baskets;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.ManyToMany;

/// <summary>
/// Pins observed NHibernate 5.7.1 many-to-many bag behavior for ADR-0035 Slice 1.
/// </summary>
[ClassDataSource<ManyToManyDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ManyToManyReference(ManyToManyDatabase database)
{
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
        var (courseId, tag1Id, _) = SeedCourseWithTags(database.DefaultSessions);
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
        var (courseId, tag1Id, _) = SeedCourseWithTags(database.DefaultSessions);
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
        var (courseId, tag1Id, _) = SeedCourseWithTags(database.DefaultSessions);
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

        var removeUpdate = log.IndexOf("update", variant.CourseTable);
        var removeDelete = log.IndexOf("delete", variant.JoinTable);
        var removeInsert = log.IndexOf("insert into", variant.JoinTable);

        await Assert.That(removeUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(removeDelete).IsGreaterThan(removeUpdate);
        await Assert.That(removeInsert).IsGreaterThan(removeDelete);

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

        var readdUpdate = log.IndexOf("update", variant.CourseTable);
        var readdDelete = log.IndexOf("delete", variant.JoinTable);
        var readdInsert = log.IndexOf("insert into", variant.JoinTable);

        await Assert.That(readdUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(readdDelete).IsGreaterThan(readdUpdate);
        await Assert.That(readdInsert).IsGreaterThan(readdDelete);

        await Assert
            .That(await database.IntColumnAsync(variant.CourseTable, "version", courseId))
            .IsEqualTo(4);

        // Modifying the inverse side still bumps Tag.Version in NH 5.7.1 with zero join writes.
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
            await Assert.That(log.IndexOf("insert into", variant.JoinTable)).IsEqualTo(-1);
            await Assert.That(log.IndexOf("update", variant.JoinTable)).IsEqualTo(-1);
            await Assert.That(log.IndexOf("delete", variant.JoinTable)).IsEqualTo(-1);
        }

        var (nlCourseId, _, _) = SeedCourseWithTags(database.NoOptLockSessions);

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

            var nlDelete = log.IndexOf("delete", CourseTagVariant.NoOptLock.JoinTable);
            var nlInsert = log.IndexOf("insert into", CourseTagVariant.NoOptLock.JoinTable);

            await Assert.That(nlDelete).IsGreaterThanOrEqualTo(0);
            await Assert.That(nlInsert).IsGreaterThan(nlDelete);
        }

        await Assert
            .That(
                await database.JoinRowCountAsync(CourseTagVariant.NoOptLock.JoinTable, nlCourseId)
            )
            .IsEqualTo(3);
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
            .That(await database.JoinRowsAsync(defaultVariant.JoinTable, courseId))
            .IsEquivalentTo([(courseId, tag1Id), (courseId, tag1Id)], CollectionOrdering.Any);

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

        var addDelete = log.IndexOf("delete", defaultVariant.JoinTable);
        var addInsert = log.IndexOf("insert into", defaultVariant.JoinTable);

        await Assert.That(addDelete).IsGreaterThanOrEqualTo(0);
        await Assert.That(addInsert).IsGreaterThan(addDelete);

        await Assert
            .That(await database.JoinRowsAsync(defaultVariant.JoinTable, courseId))
            .IsEquivalentTo(
                [(courseId, tag1Id), (courseId, tag1Id), (courseId, tag2Id)],
                CollectionOrdering.Any
            );

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var course = session.Get<Course>(courseId);
            var firstDup = course.Tags.First(t => t.Id == tag1Id);

            log.Clear();
            course.Tags.Remove(firstDup);
            tx.Commit();
        }

        var remDelete = log.IndexOf("delete", defaultVariant.JoinTable);
        var remInsert = log.IndexOf("insert into", defaultVariant.JoinTable);

        await Assert.That(remDelete).IsGreaterThanOrEqualTo(0);
        await Assert.That(remInsert).IsGreaterThan(remDelete);

        await Assert
            .That(await database.JoinRowsAsync(defaultVariant.JoinTable, courseId))
            .IsEquivalentTo([(courseId, tag1Id), (courseId, tag2Id)], CollectionOrdering.Any);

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
        var (courseId, tag1Id, _) = SeedCourseWithTags(database.DefaultSessions);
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
            await Assert.That(log.IndexOf("select", variant.JoinTable)).IsGreaterThanOrEqualTo(0);

            log.Clear();
            tx.Commit();

            var commitDelete = log.IndexOf("delete", variant.JoinTable);
            var commitInsert = log.IndexOf("insert into", variant.JoinTable);

            await Assert.That(commitDelete).IsGreaterThanOrEqualTo(0);
            await Assert.That(commitInsert).IsGreaterThan(commitDelete);
        }

        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, courseId))
            .IsEqualTo(3);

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

            var deleteIndex = log.IndexOf("delete", variant.JoinTable);
            var insertIndex = log.IndexOf("insert into", variant.JoinTable);

            await Assert.That(deleteIndex).IsGreaterThanOrEqualTo(0);
            await Assert.That(log.Statements[deleteIndex]).Contains("course_id");
            await Assert.That(log.Statements[deleteIndex]).DoesNotContain("tag_id");
            await Assert.That(insertIndex).IsGreaterThan(deleteIndex);
        }

        await Assert
            .That(await database.JoinRowCountAsync(variant.JoinTable, courseId))
            .IsEqualTo(2);
    }

    private static (Guid CourseId, Guid Tag1Id, Guid Tag2Id) SeedCourseWithTags(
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

        return (courseId, tag1Id, tag2Id);
    }
}
