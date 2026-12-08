using System;
using Torpor.Mapping;

namespace Layered.Infrastructure;

public sealed class NoteMapping : ClassMapping<Note>
{
    public NoteMapping()
    {
        Table("notes");
        Id<Guid>("_id");
        Field<string>("_text");
    }
}
