using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.ManyToMany;

/// <summary>Owning-side entity with a many-to-many bag of tags.</summary>
public class Course
{
    public virtual Guid Id { get; set; }
    public virtual int Version { get; set; }
    public virtual string Title { get; set; } = string.Empty;
    public virtual IList<Tag> Tags { get; set; } = [];
}

/// <summary>Inverse-side entity with a many-to-many bag of courses.</summary>
public class Tag
{
    public virtual Guid Id { get; set; }
    public virtual int Version { get; set; }
    public virtual string Name { get; set; } = string.Empty;
    public virtual IList<Course> Courses { get; set; } = [];
}
