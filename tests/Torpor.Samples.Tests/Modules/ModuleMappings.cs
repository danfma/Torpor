using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Modules;

namespace Torpor.Samples.Tests.Modules;

/// <summary>The academic module's enrollments: <c>academic.enrollments</c>.</summary>
public sealed class CourseEnrollmentMapping : ClassMapping<CourseEnrollment>
{
    public CourseEnrollmentMapping()
    {
        Schema("academic");
        Table("enrollments");
        Id<Guid>("<Id>k__BackingField");
        Property(enrollment => enrollment.Student);
        Version(enrollment => enrollment.Version);
        OneToMany<BilledEnrollment>("_charges")
            .Inverse("_course")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

/// <summary>The billing module's enrollments: the same table name, in the <c>billing</c> schema.</summary>
public sealed class BilledEnrollmentMapping : ClassMapping<BilledEnrollment>
{
    public BilledEnrollmentMapping()
    {
        Schema("billing");
        Table("enrollments");
        Id<Guid>("<Id>k__BackingField");
        Property(enrollment => enrollment.Amount);
        ManyToOne<CourseEnrollment, Guid>("_course");
    }
}

/// <summary>A tenant-owned table in a schema: <c>academic.scholarships</c>.</summary>
public sealed class ScholarshipMapping : ClassMapping<Scholarship>
{
    public ScholarshipMapping()
    {
        Schema("academic");
        Table("scholarships");
        Id<Guid>("<Id>k__BackingField");
        TenantId(scholarship => scholarship.Tenant);
        Property(scholarship => scholarship.Title);
    }
}
