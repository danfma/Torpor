using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Modules;

/// <summary>
/// The academic module's enrollment, stored in <c>academic.enrollments</c>. The billing module keeps
/// its own table with the same name in its own schema (<see cref="BilledEnrollment"/>), as a modular
/// monolith with one schema per module does.
/// </summary>
public sealed class CourseEnrollment : IIdentified<Guid>
{
    // Replaced by a persistent bag when attached to a session.
#pragma warning disable CA1859
    private IList<BilledEnrollment> _charges = new List<BilledEnrollment>();
#pragma warning restore CA1859

    private CourseEnrollment() { }

    public CourseEnrollment(Guid id, string student)
    {
        Id = id;
        Student = student;
    }

    public Guid Id { get; private set; }

    public string Student { get; private set; } = "";

    public int Version { get; private set; }

    public IEnumerable<BilledEnrollment> Charges => _charges;

    public void Rename(string student) => Student = student;

    public void Charge(BilledEnrollment charge)
    {
        _charges.Add(charge);
        charge.BillFor(this);
    }

    public void Waive(BilledEnrollment charge) => _charges.Remove(charge);
}
