using System;

namespace Torpor.Sessions;

/// <summary>
/// A table-per-hierarchy row does not belong to the requested entity type (ADR-0034): either the
/// discriminator column held <see langword="null"/> or an unknown value during hydration/refresh,
/// or a lookup/query/refresh targeted a sibling subtype than the row or tracked instance holds.
/// Named after NHibernate's <c>WrongClassException</c>.
/// </summary>
public sealed class WrongClassException : InvalidOperationException
{
    /// <summary>Initializes the exception for a discriminator or subtype mismatch.</summary>
    /// <param name="rootType">The root entity type of the hierarchy.</param>
    /// <param name="expectedType">
    /// The requested concrete or intermediate entity type, or <see langword="null"/> when the
    /// discriminator value did not match any mapped type in the hierarchy.
    /// </param>
    /// <param name="identifier">The identifier of the row or tracked entity.</param>
    /// <param name="discriminatorValue">
    /// The raw or typed discriminator value read from the database, or the runtime CLR type when
    /// detected against a live tracked instance; <see langword="null"/> for SQL <c>NULL</c>.
    /// </param>
    public WrongClassException(
        Type rootType,
        Type? expectedType,
        object identifier,
        object? discriminatorValue
    )
        : base(MessageOf(rootType, expectedType, identifier, discriminatorValue))
    {
        ArgumentNullException.ThrowIfNull(rootType);
        ArgumentNullException.ThrowIfNull(identifier);

        RootType = rootType;
        ExpectedType = expectedType;
        Identifier = identifier;
        DiscriminatorValue = discriminatorValue;
    }

    /// <summary>Gets the root entity type of the hierarchy.</summary>
    public Type RootType { get; }

    /// <summary>
    /// Gets the requested subtype, or <see langword="null"/> when the discriminator matched no
    /// mapped type in the hierarchy.
    /// </summary>
    public Type? ExpectedType { get; }

    /// <summary>Gets the identifier of the row or tracked instance.</summary>
    public object Identifier { get; }

    /// <summary>Gets the mismatched discriminator value, or <see langword="null"/> when SQL <c>NULL</c>.</summary>
    public object? DiscriminatorValue { get; }

    private static string MessageOf(
        Type rootType,
        Type? expectedType,
        object identifier,
        object? discriminatorValue
    )
    {
        var rootName = rootType?.FullName ?? rootType?.Name;
        var discText = discriminatorValue is null ? "NULL" : $"'{discriminatorValue}'";

        if (expectedType is null)
        {
            return $"Row of hierarchy '{rootName}' with identifier '{identifier}' has unrecognized discriminator {discText}.";
        }

        var expectedName = expectedType.FullName ?? expectedType.Name;

        return $"Row of hierarchy '{rootName}' with identifier '{identifier}' is not of expected type '{expectedName}' (discriminator {discText}).";
    }
}
