using System;
using System.Linq;

namespace Torpor.Sql;

/// <summary>
/// The members a result fills in a projected type, in the order the projection numbers them
/// (ADR-0006, Decision 7): what <see cref="EntityShape"/> is to an entity. Immutable and
/// thread-safe.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code.</b> Generated projection code compiled into user
/// assemblies calls <see cref="Create"/>, <see cref="NullInMember"/> and <see cref="NullInProjectedMember"/>. Before 1.0 any release may
/// break them, recorded as <c>feat!:</c> or <c>refactor!:</c>, and user assemblies are rebuilt;
/// from 1.0 they change only additively.
/// </remarks>
public sealed class ProjectionShape
{
    private readonly ProjectionMember[] _members;

    private ProjectionShape(string resultName, ProjectionMember[] members)
    {
        ResultName = resultName;
        _members = members;
    }

    /// <summary>Gets the projected type's name, as error messages show it.</summary>
    public string ResultName { get; }

    /// <summary>Gets the number of members.</summary>
    public int MemberCount => _members.Length;

    /// <summary>Gets the member a projection numbers <paramref name="member"/>.</summary>
    /// <param name="member">The member's position in the shape.</param>
    /// <returns>The member.</returns>
    internal ProjectionMember MemberAt(int member) => _members[member];

    /// <summary>
    /// Creates the error of an SQL NULL read into a member that cannot hold it. A projection asks
    /// for NULL before reading every non-nullable member, because arbitrary SQL (an outer join)
    /// returns NULLs that no schema excludes.
    /// </summary>
    /// <param name="member">The member's position in the shape.</param>
    /// <param name="column">The result column that held the NULL.</param>
    /// <returns>The exception to throw, naming the member, the projected type and the column.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The shape has no such member.</exception>
    public InvalidOperationException NullInMember(int member, string column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(member);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(member, _members.Length);

        return new InvalidOperationException(
            $"Column '{column}' is NULL but member '{_members[member].Name}' of '{ResultName}' is not nullable. "
                + "Declare the member nullable, or leave the NULLs out in SQL."
        );
    }

    /// <summary>
    /// The same error for a column a criteria projects, which the application can filter.
    /// </summary>
    /// <param name="member">The member's position in the shape.</param>
    /// <param name="column">The result column that held the NULL, by its database name.</param>
    /// <returns>The exception to throw, naming the member, the projected type and the column.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The shape has no such member.</exception>
    public InvalidOperationException NullInProjectedMember(int member, string column)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(member);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(member, _members.Length);

        return new InvalidOperationException(
            $"Column '{column}' is NULL but member '{_members[member].Name}' of '{ResultName}' is not nullable. "
                + "Declare the member nullable, or filter the NULLs with IsNotNull()."
        );
    }

    /// <summary>Creates the shape of a projected type.</summary>
    /// <param name="resultName">The projected type's name, for the messages.</param>
    /// <param name="members">The members, in the order the projection numbers them; may be empty.</param>
    /// <returns>The shape.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="resultName"/> is null, empty or whitespace; a member is null; or two members
    /// accept the same column name, ignoring case, so a column could fill either.
    /// </exception>
    public static ProjectionShape Create(string resultName, params ProjectionMember[] members)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resultName);
        ArgumentNullException.ThrowIfNull(members);

        if (members.Contains(null))
        {
            throw new ArgumentException("A member is null.", nameof(members));
        }

        var owned = (ProjectionMember[])members.Clone();

        RejectSharedNames(resultName, owned);

        return new ProjectionShape(resultName, owned);
    }

    private static void RejectSharedNames(string resultName, ProjectionMember[] members)
    {
        for (var later = 1; later < members.Length; later++)
        {
            foreach (var name in members[later].AcceptedNames)
            {
                for (var earlier = 0; earlier < later; earlier++)
                {
                    if (members[earlier].Accepts(name))
                    {
                        throw new ArgumentException(
                            $"Members '{members[earlier].Name}' and '{members[later].Name}' of '{resultName}' both accept column '{name}'.",
                            nameof(members)
                        );
                    }
                }
            }
        }
    }
}
