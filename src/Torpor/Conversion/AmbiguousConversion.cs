using System.Collections.Generic;
using System.Linq;
using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>
/// The entry of a type that two different registrations claim (two converters, or a converter and
/// a component). Both slots of a struct, <c>T</c> and <c>T?</c>, get one.
/// </summary>
internal sealed class AmbiguousConversion<T> : RejectedConversion<T>
{
    private readonly int _count;
    private readonly string _registrations;

    /// <summary>Initializes the entry.</summary>
    /// <param name="registrations">The distinct registrations of <typeparamref name="T"/>.</param>
    public AmbiguousConversion(IReadOnlyList<ValueConversion> registrations)
    {
        _count = registrations.Count;

        _registrations = string.Join(
            "; ",
            registrations.Select(registration => registration.Registration)
        );
    }

    public override string Registration => _registrations;

    protected override string Reason =>
        $"'{TypeNames.Of<T>()}' is ambiguous: this session factory registers {_count} value "
        + $"conversions for it ({_registrations}). Keep one converter per type across the mappings "
        + "of a session factory, or map the type as a component everywhere.";
}
