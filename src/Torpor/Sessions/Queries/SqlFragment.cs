using System;
using Torpor.Sessions.Queries.Fragments;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A part of a native query: SQL text with its values, made from an interpolated string and spliced
/// into <see cref="ISession.CreateSQLQuery"/> by a hole (ADR-0042). NHibernate calls such pieces
/// fragments; unlike its <c>SqlString</c>, this one is never made from a <see cref="string"/>.
/// </summary>
/// <remarks>
/// <para>
/// <c>var filter = SqlFragment.Of($"o.status = {status}");</c> then
/// <c>session.CreateSQLQuery($"SELECT o.id FROM orders o {SqlFragment.Where(filter)}")</c> sends
/// <c>SELECT o.id FROM orders o WHERE (o.status = $1)</c>. A fragment holds no placeholder: the
/// statement it is spliced into numbers its holes, and binds each as a direct hole of that session
/// would. It is immutable and holds no session, so it can be a field, outlive an
/// <see langword="await"/> and serve both session kinds and several threads. Values are kept by
/// reference: an array changed before the splice binds its new content.
/// </para>
/// <para>
/// <b>Conditions go through <see cref="And"/>, <see cref="Or"/> or <see cref="Where"/></b>, the
/// tenant predicate included and first: they add the parentheses, and a fragment spliced directly
/// gets none. Each part must be lexically complete, with its own parentheses, quotes and comments
/// closed: Torpor does not parse SQL, and a part that is not can widen a statement with no error. Do
/// not write placeholders such as <c>$1</c> in the text: the number would refer to whatever the whole
/// statement binds first.
/// </para>
/// <para>
/// A fragment is not a value: any hole that would bind one as a parameter throws.
/// <c>default(<see cref="SqlFragment"/>)</c> is not <see cref="Empty"/> and throws wherever it is used,
/// so a part nobody assigned cannot vanish from a statement.
/// </para>
/// </remarks>
public readonly struct SqlFragment
{
    private readonly SqlFragmentContent? _content;

    internal SqlFragment(SqlFragmentContent content) => _content = content;

    /// <summary>
    /// Gets the fragment that writes nothing: "no condition here". It is not
    /// <c>default(<see cref="SqlFragment"/>)</c>, which throws.
    /// </summary>
    public static SqlFragment Empty => new(SqlFragmentContent.Empty);

    /// <summary>Gets a value indicating whether the fragment writes no text and binds no value.</summary>
    /// <exception cref="InvalidOperationException">The fragment is <c>default</c>.</exception>
    public bool IsEmpty => Content.IsEmpty;

    /// <summary>Gets what the fragment holds.</summary>
    /// <exception cref="InvalidOperationException">The fragment is <c>default</c>.</exception>
    internal SqlFragmentContent Content =>
        _content
        ?? throw new InvalidOperationException(
            "default(SqlFragment) is an unassigned part, not an empty one; create it with SqlFragment.Of, And, Or or Where, or use SqlFragment.Empty."
        );

    /// <summary>
    /// Makes a fragment from an interpolated string: the literal text is SQL, and every hole is a
    /// value, a <see cref="Sql.MappedName"/> or another fragment. A literal text that contains
    /// <c>--</c> ends with a line break, so its comment cannot hide what follows it.
    /// </summary>
    /// <param name="sql">The interpolated string; the call consumes it.</param>
    /// <returns>The fragment, which owns its memory.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="sql"/> is <c>default</c>, or an earlier call consumed it.
    /// </exception>
    public static SqlFragment Of(ref SqlFragmentHandler sql) => new(sql.Complete());

    /// <summary>
    /// Joins conditions with <c>AND</c>, each in parentheses and the whole too.
    /// <see cref="Empty"/> parts are dropped; with none left the result is <see cref="Empty"/>.
    /// </summary>
    /// <param name="conditions">The conditions.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="InvalidOperationException">A part is <c>default</c>.</exception>
    public static SqlFragment And(params ReadOnlySpan<SqlFragment> conditions) =>
        new(FragmentConditions.Group(conditions, " AND "));

    /// <summary>
    /// Joins conditions with <c>OR</c>, each in parentheses and the whole too.
    /// <see cref="Empty"/> parts are dropped; when every part is empty the result is
    /// <see cref="Empty"/>.
    /// </summary>
    /// <param name="conditions">The conditions; at least one.</param>
    /// <returns>The condition.</returns>
    /// <exception cref="ArgumentException">
    /// There is no argument, as for a list of allowed values that is empty: leaving the condition out
    /// would return every row.
    /// </exception>
    /// <exception cref="InvalidOperationException">A part is <c>default</c>.</exception>
    public static SqlFragment Or(params ReadOnlySpan<SqlFragment> conditions)
    {
        if (conditions.IsEmpty)
        {
            throw new ArgumentException(
                "Or needs a condition: of none it would ask for no row, and leaving it out would return every row. Decide before the query.",
                nameof(conditions)
            );
        }

        return new(FragmentConditions.Group(conditions, " OR "));
    }

    /// <summary>
    /// Writes <c>WHERE</c> and the conditions joined with <c>AND</c>, each in parentheses.
    /// <see cref="Empty"/> parts are dropped; with none left the result is <see cref="Empty"/>, so a
    /// <c>DELETE</c> or an <c>UPDATE</c> then touches every row: check <see cref="IsEmpty"/> first.
    /// </summary>
    /// <param name="conditions">The conditions.</param>
    /// <returns>The clause.</returns>
    /// <exception cref="InvalidOperationException">A part is <c>default</c>.</exception>
    public static SqlFragment Where(params ReadOnlySpan<SqlFragment> conditions) =>
        new(FragmentConditions.Where(conditions));
}
