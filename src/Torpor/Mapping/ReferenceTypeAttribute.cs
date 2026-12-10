using System;

namespace Torpor.Mapping;

/// <summary>
/// Names, once per infrastructure assembly, the reference type the domain declares for its
/// many-to-one associations (ADR-0022, Decision 2): <c>[assembly: ReferenceType(typeof(Reference&lt;,&gt;))]</c>.
/// The type is the domain's own, found by shape, so the domain references nothing of Torpor.
/// </summary>
/// <remarks>
/// <para>
/// The generator reads this attribute at build time and never runs it. The type must be a generic
/// struct with two type parameters (the target and its key), whose two one-parameter constructors
/// take a loaded state and a key-only state, and which offers <c>HasValue</c> and one
/// <c>TryGetValue</c> per state. Pass the open generic type, never a closed one. A reference whose
/// member holds only the key (<c>.KeyOnly()</c>) needs no reference type.
/// </para>
/// <para>
/// One reference type per infrastructure assembly: two domains mapped by one assembly share it.
/// </para>
/// </remarks>
/// <param name="definition">The open generic definition of the domain's reference type.</param>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class ReferenceTypeAttribute(Type definition) : Attribute
{
    /// <summary>Gets the open generic definition of the domain's reference type.</summary>
    public Type Definition { get; } = definition;
}
