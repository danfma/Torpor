#nullable disable

// TORP0020 is an error by default: Torpor honours nullable reference types and an oblivious type
// has no declared nullability. This pragma is the opt-out (an .editorconfig severity works too);
// the column is then read as nullable, which the tests of this scenario assert.
#pragma warning disable TORP0020

using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Memos;

/// <summary>
/// Declared without nullable annotations: <c>Field&lt;string&gt;</c> is oblivious here, so the
/// column is read as nullable.
/// </summary>
public sealed class ObliviousMemoMapping : ClassMapping<LegacyMemo>
{
    public ObliviousMemoMapping()
    {
        Table("memos");
        Id<Guid>("_id");
        Field<string>("_remark");
    }
}
