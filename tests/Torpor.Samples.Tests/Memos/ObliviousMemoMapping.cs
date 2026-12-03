#nullable disable

using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Memos;

/// <summary>
/// Declared without nullable annotations: <c>Field&lt;string&gt;</c> is oblivious here, so the
/// column is read as nullable.
/// </summary>
public sealed class ObliviousMemoMapping : ClassMapping<Memo>
{
    public ObliviousMemoMapping()
    {
        Table("memos");
        Id<Guid>("_id");
        Field<string>("_remark");
    }
}
