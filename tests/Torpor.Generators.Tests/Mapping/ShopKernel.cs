namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The reference type of the shop domain, as the harness gives it to every domain and names it in every
/// infrastructure compilation (ADR-0022, Decision 2). <see cref="Source"/> is the variant without the
/// kernel's <c>IIdentified</c> constraint (option K3), so a test entity needs no <c>Id</c> property;
/// <see cref="Documented"/> is the documented source itself (K2, a <c>[Union]</c>).
/// </summary>
internal static class ShopKernel
{
    /// <summary>The attribute an infrastructure assembly carries.</summary>
    public const string Declaration =
        "[assembly: Torpor.Mapping.ReferenceType(typeof(Shop.Kernel.Reference<,>))]";

    /// <summary>The namespace the kernel is in.</summary>
    public const string Namespace = "Shop.Kernel";

    private const string Open =
        "using System;\nusing System.Runtime.CompilerServices;\nnamespace Shop.Kernel\n{\n";

    private const string Close = "\n}\n";

    /// <summary>The reference type without the identity constraint: the default of the harness.</summary>
    public const string Source =
        Open
        + """
            public readonly record struct Loaded<T>(T Target)
                where T : class;

            public readonly record struct Unloaded<TId>(TId Key)
                where TId : notnull;

            public readonly struct Reference<T, TId>
                where T : class
                where TId : notnull, IEquatable<TId>
            {
                private readonly T? _target;
                private readonly TId _key;
                private readonly bool _hasKey;

                public Reference(Loaded<T>? loaded)
                {
                    _target = loaded?.Target;
                    _key = default!;
                }

                public Reference(Unloaded<TId>? unloaded)
                {
                    _key = unloaded is { } state ? state.Key : default!;
                    _hasKey = unloaded.HasValue;
                }

                public bool HasValue => _target is not null || _hasKey;

                public T Target => _target ?? throw new InvalidOperationException("Not loaded.");

                public bool TryGetValue(out Loaded<T> value)
                {
                    value = new Loaded<T>(_target!);

                    return _target is not null;
                }

                public bool TryGetValue(out Unloaded<TId> value)
                {
                    value = new Unloaded<TId>(_key);

                    return _hasKey;
                }
            }
            """
        + Close;

    /// <summary>The language's union attribute and interface, which a net10.0 domain declares itself.</summary>
    public const string UnionPolyfill = """
        namespace System.Runtime.CompilerServices
        {

            [AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, AllowMultiple = false)]
            internal sealed class UnionAttribute : Attribute;

            internal interface IUnion
            {
                object? Value { get; }
            }
        }
        """;

    /// <summary>The documented source of ADR-0022 (K2, a <c>[Union]</c>), in the namespace <c>Shop.Kernel</c>; add <see cref="UnionPolyfill"/> on net10.0.</summary>
    public const string Documented =
        Open
        + """
            public interface IIdentified<out TId>
            {
                TId Id { get; }
            }

            public readonly record struct Loaded<T>(T Target)
                where T : class;

            public readonly record struct Unloaded<TId>(TId Key)
                where TId : notnull;

            [Union]
            public readonly struct Reference<T, TId> : IUnion
                where T : class, IIdentified<TId>
                where TId : notnull, IEquatable<TId>
            {
                private readonly T? _target;
                private readonly TId _key;
                private readonly bool _hasKey;

                public Reference(Loaded<T>? loaded)
                {
                    if (loaded is { Target: null })
                    {
                        throw new ArgumentException("A loaded reference needs its target.", nameof(loaded));
                    }

                    _target = loaded?.Target;
                    _key = default!;
                }

                public Reference(Unloaded<TId>? unloaded)
                {
                    if (!typeof(TId).IsValueType && unloaded is { Key: null })
                    {
                        throw new ArgumentException("A key-only reference needs its key.", nameof(unloaded));
                    }

                    _key = unloaded is { } state ? state.Key : default!;
                    _hasKey = unloaded.HasValue;
                }

                public object? Value =>
                    _target is not null ? new Loaded<T>(_target)
                    : _hasKey ? new Unloaded<TId>(_key)
                    : null;

                public bool HasValue => _target is not null || _hasKey;

                public T Target => _target ?? throw new InvalidOperationException("Not loaded.");

                public TId Key =>
                    _target is not null ? _target.Id
                    : _hasKey ? _key
                    : throw new InvalidOperationException("Empty.");

                public bool TryGetValue(out Loaded<T> value)
                {
                    value = new Loaded<T>(_target!);

                    return _target is not null;
                }

                public bool TryGetValue(out Unloaded<TId> value)
                {
                    value = new Unloaded<TId>(_key);

                    return _hasKey;
                }
            }
            """
        + Close;

    /// <summary>Wraps declarations of the shop's kernel in its namespace, with the usings they share.</summary>
    public static string Kernel(string declarations) => Open + declarations + Close;
}
