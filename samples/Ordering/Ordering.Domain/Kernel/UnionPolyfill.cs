// C# 15 declares these in the runtime of net11.0; a net10.0 domain declares them itself (ADR-0022,
// Decision 1). They are internal: the language finds them by name, and a consumer on net11.0
// meets the runtime's own.
namespace System.Runtime.CompilerServices;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
internal sealed class UnionAttribute : Attribute;

internal interface IUnion
{
    object? Value { get; }
}
