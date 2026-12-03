using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Revisions;

/// <summary>Maps the inherited auto-property with the documented backing-field workaround.</summary>
public sealed class DocumentMapping : ClassMapping<Document>
{
    public DocumentMapping()
    {
        Table("documents");
        Id<Guid>("_id");
        Field<string>("_title");
        Field<int>("<Revision>k__BackingField").DeclaredOn<RevisedEntity>();
    }
}
