using System;

namespace Torpor.Sql;

/// <summary>
/// One member of a projected type as a result fills it (ADR-0006, Decision 7): the column names it
/// accepts, and whether it needs a column. Immutable.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code.</b> Generated projection code compiled into user
/// assemblies calls <see cref="Needed"/> and <see cref="Optional"/>. Before 1.0 any release may
/// break them, recorded as <c>feat!:</c> or <c>refactor!:</c>, and user assemblies are rebuilt;
/// from 1.0 they change only additively.
/// </remarks>
public sealed class ProjectionMember
{
    private readonly string[] _acceptedNames;

    private ProjectionMember(string name, bool isNeeded, string[] acceptedNames)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(acceptedNames);

        if (acceptedNames.Length == 0)
        {
            throw new ArgumentException(
                $"Member '{name}' needs at least one accepted column name.",
                nameof(acceptedNames)
            );
        }

        foreach (var acceptedName in acceptedNames)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(acceptedName, nameof(acceptedNames));
        }

        Name = name;
        IsNeeded = isNeeded;
        _acceptedNames = [.. acceptedNames];
    }

    /// <summary>Gets the member's name, as error messages show it.</summary>
    public string Name { get; }

    /// <summary>
    /// Gets whether a result without a column for the member is an error: true for a constructor
    /// parameter without a default, a <c>required</c> property and an <c>init</c> property.
    /// </summary>
    public bool IsNeeded { get; }

    /// <summary>Gets the column names the member accepts.</summary>
    internal ReadOnlySpan<string> AcceptedNames => _acceptedNames;

    /// <summary>
    /// Tells whether the member accepts a result column: one of its names, ignoring case ordinally,
    /// as PostgreSQL folds unquoted names to lower case and no culture may change a match.
    /// </summary>
    /// <param name="column">The result column's name.</param>
    /// <returns>Whether the column fills this member.</returns>
    internal bool Accepts(string column)
    {
        foreach (var acceptedName in _acceptedNames)
        {
            if (string.Equals(acceptedName, column, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Creates a member that every result must have a column for.</summary>
    /// <param name="name">The member's name.</param>
    /// <param name="acceptedNames">The column names it accepts: at least one.</param>
    /// <returns>The member.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> or an accepted name is null, empty or whitespace, or there is no
    /// accepted name.
    /// </exception>
    public static ProjectionMember Needed(string name, params string[] acceptedNames) =>
        new(name, isNeeded: true, acceptedNames);

    /// <summary>
    /// Creates a member a result may leave out: a constructor parameter with a default, or a
    /// settable property, which then stays as constructed.
    /// </summary>
    /// <param name="name">The member's name.</param>
    /// <param name="acceptedNames">The column names it accepts: at least one.</param>
    /// <returns>The member.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> or an accepted name is null, empty or whitespace, or there is no
    /// accepted name.
    /// </exception>
    public static ProjectionMember Optional(string name, params string[] acceptedNames) =>
        new(name, isNeeded: false, acceptedNames);
}
