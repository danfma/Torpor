using System;
using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Which member names the generated code can use: each mapped member becomes a snapshot property,
/// a constructor parameter and an accessor method, so its name must be a valid, non-keyword
/// identifier that does not collide with the generated types or with <see cref="object"/> members.
/// </summary>
internal sealed class GeneratedMemberNames
{
    private static readonly string[] ObjectMembers =
    [
        nameof(Equals),
        nameof(GetHashCode),
        nameof(GetType),
        nameof(ToString),
        nameof(MemberwiseClone),
        "Finalize",
        nameof(ReferenceEquals),
    ];

    private readonly HashSet<string> _reserved;

    public GeneratedMemberNames(string typeStem)
    {
        _reserved = new HashSet<string>(ObjectMembers, StringComparer.Ordinal)
        {
            EntityMap.AccessorsClass,
            EntityMap.ReservedAccessor,
            EntityMap.SnapshotTypeOf(typeStem),
            EntityMap.PersistenceTypeOf(typeStem),
        };
    }

    public bool Accepts(string name) =>
        SyntaxFacts.IsValidIdentifier(name)
        && SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
        && !_reserved.Contains(name);
}
