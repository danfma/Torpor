using System;
using System.Collections.Immutable;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The contract between reading and emission: every name the generated code occupies. Emitters write
/// these names, and the reader rejects mapped members that would take one of them.
/// </summary>
internal static class GeneratedCodeNames
{
    /// <summary>Nested class of the persistence type that holds the <c>[UnsafeAccessor]</c> declarations.</summary>
    public const string AccessorsClass = "Accessors";

    /// <summary>Accessor of the entity's parameterless constructor.</summary>
    public const string Instantiate = "Instantiate";

    /// <summary>Helper of <c>Verify()</c> that checks one field accessor.</summary>
    public const string ProbeField = "ProbeField";

    /// <summary>Helper of <c>Verify()</c> that checks the constructor accessor.</summary>
    public const string ProbeConstructor = "ProbeConstructor";

    /// <summary>Helper of hydration that calls a value converter.</summary>
    public const string FromProvider = "FromProvider";

    /// <summary>Suffix of the snapshot struct: <c>Order</c> gives <c>OrderSnapshot</c>.</summary>
    public const string SnapshotSuffix = "Snapshot";

    /// <summary>Suffix of the persistence class: <c>Order</c> gives <c>OrderPersistence</c>.</summary>
    public const string PersistenceSuffix = "Persistence";

    /// <summary>The per-assembly class with <c>VerifyAll()</c>.</summary>
    public const string Registry = "TorporMappings";

    private static readonly ImmutableArray<string> ObjectMembers =
    [
        nameof(Equals),
        nameof(GetHashCode),
        nameof(GetType),
        nameof(ToString),
        nameof(MemberwiseClone),
        "Finalize",
        nameof(ReferenceEquals),
    ];

    public static string SnapshotTypeOf(string typeStem) => typeStem + SnapshotSuffix;

    public static string PersistenceTypeOf(string typeStem) => typeStem + PersistenceSuffix;

    /// <summary>
    /// Names no accessor may take: an accessor named after the class that declares it, after the
    /// constructor accessor, after a generated type or after an <see cref="object"/> member would not
    /// compile or would hide the inherited member.
    /// </summary>
    public static ImmutableHashSet<string> ReservedMemberNames(string typeStem) =>
        ImmutableHashSet
            .Create(StringComparer.Ordinal, [.. ObjectMembers])
            .Union([
                AccessorsClass,
                Instantiate,
                SnapshotTypeOf(typeStem),
                PersistenceTypeOf(typeStem),
            ]);
}
