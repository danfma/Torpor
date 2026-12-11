using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Modules;

/// <summary>
/// The billing module's row for an enrollment, stored in <c>billing.enrollments</c>: the same table
/// name as the academic module's, in another schema, with a foreign key across the two schemas.
/// </summary>
public sealed class BilledEnrollment
{
    private Reference<CourseEnrollment, Guid> _course;

    private BilledEnrollment() { }

    public BilledEnrollment(Guid id, decimal amount)
    {
        Id = id;
        Amount = amount;
    }

    public Guid Id { get; private set; }

    public decimal Amount { get; private set; }

    public CourseEnrollment Course => _course.Target;

    public Guid CourseId => _course.HasValue ? _course.Key : default;

    public void Reprice(decimal amount) => Amount = amount;

    public void BillFor(CourseEnrollment course) => _course = course;
}
