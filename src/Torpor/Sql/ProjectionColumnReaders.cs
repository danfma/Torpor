using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sql;

/// <summary>
/// The column readers that fill a projection's members in a criteria (ADR-0041, Decision 2), each
/// converting as entity hydration does. <see cref="None"/> is what native SQL passes: it does not
/// know which column it reads, so members are read by their type.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code.</b> Generated projection code compiled into user
/// assemblies calls <see cref="IsNone"/>, <see cref="TryGet{TMember}"/> and
/// <see cref="EnsureMember{TMember}"/>; neither <see cref="None"/> nor <see cref="Has"/> has a
/// generated caller. Before 1.0 any release may break them, recorded as
/// <c>feat!:</c> or <c>refactor!:</c>, and user assemblies are rebuilt; from 1.0 they change only
/// additively.
/// </remarks>
public readonly struct ProjectionColumnReaders
{
    private readonly Member[]? _members;
    private readonly ProjectionShape? _shape;

    internal ProjectionColumnReaders(ProjectionShape shape, Member[] members)
    {
        _shape = shape;
        _members = members;
    }

    /// <summary>Gets the value native SQL passes: no member has a column reader.</summary>
    public static ProjectionColumnReaders None => default;

    /// <summary>Gets whether this is <see cref="None"/>.</summary>
    public bool IsNone => _members is null;

    /// <summary>Tells whether a column fills a member.</summary>
    /// <param name="member">The member's position in the projection's shape.</param>
    /// <returns>False for a member no column fills, and always for <see cref="None"/>.</returns>
    public bool Has(int member) => _members is { } members && members[member].Read is not null;

    /// <summary>Gets the reader of the column that fills a member.</summary>
    /// <typeparam name="TMember">The member's type, never its nullable form.</typeparam>
    /// <param name="member">The member's position in the projection's shape.</param>
    /// <param name="read">The reader, for a value that is not NULL.</param>
    /// <returns>False when no column of exactly that type fills the member.</returns>
    public bool TryGet<TMember>(
        int member,
        [NotNullWhen(true)] out Func<DbDataReader, int, TMember>? read
    )
    {
        // The delegate alone would also pass for a base type of the column's, which it is covariant in.
        read =
            _members?[member] is { } column && column.ValueType == typeof(TMember)
                ? (Func<DbDataReader, int, TMember>?)column.Read
                : null;

        return read is not null;
    }

    /// <summary>
    /// Refuses, before any I/O, a column whose type is not the member's: an <c>int</c> column does
    /// not fill a <c>long</c> member. A member no column fills is not checked.
    /// </summary>
    /// <typeparam name="TMember">The member's type, never its nullable form.</typeparam>
    /// <param name="member">The member's position in the projection's shape.</param>
    /// <exception cref="InvalidOperationException">The column has another type.</exception>
    public void EnsureMember<TMember>(int member)
    {
        if (!Has(member))
        {
            return;
        }

        var (column, type, _) = _members![member];

        if (type != typeof(TMember))
        {
            throw new InvalidOperationException(
                $"Member '{_shape!.MemberAt(member).Name}' of '{_shape.ResultName}' is a {TypeNames.Of<TMember>()}, "
                    + $"but the column aliased '{column}' reads a {TypeNames.Of(type!)}. Declare the member with the column's type or its nullable form."
            );
        }
    }

    /// <summary>The column that fills one member; the default fills none.</summary>
    internal readonly record struct Member(string? Column, Type? ValueType, Delegate? Read);
}
