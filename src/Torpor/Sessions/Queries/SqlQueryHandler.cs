using System;
using System.Buffers;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Torpor.Sessions.Queries.Fragments;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Builds a native query from an interpolated string: the literal text is SQL, and every hole is a
/// parameter, whatever its type (ADR-0006, Decision 3), except a <see cref="MappedName"/> and a
/// <see cref="SqlFragment"/>, which are text. The compiler creates it for
/// <see cref="ISession.CreateSQLQuery"/>; user code never names it.
/// </summary>
/// <remarks>
/// <para>
/// <c>$"SELECT count(*) FROM orders WHERE status = {status}"</c> sends
/// <c>SELECT count(*) FROM orders WHERE status = $1</c>, with <c>status</c> bound as a typed
/// parameter in the driver's placeholder style. A <see cref="string"/> hole is a parameter too, never
/// text, so a hole cannot inject SQL. There is no format or alignment (<c>{x:N2}</c> does not
/// compile), and no <see cref="string"/> overload of <see cref="ISession.CreateSQLQuery"/>. Do not
/// write placeholders such as <c>$1</c> in the text: Torpor does not parse it.
/// </para>
/// <para>
/// A value binds without boxing. A value object binds through the converter its mapping
/// registered; a <see cref="Nullable{T}"/> binds its value or the typed NULL of its type. A NULL the
/// driver cannot type (a <see cref="DateTime"/>, for one) needs a cast in the text, such as
/// <c>{at}::timestamptz</c>.
/// </para>
/// <para>
/// A <see langword="ref struct">ref struct</see>, so it cannot outlive the call: a hole cannot
/// contain <see langword="await"/>; await into a local first. The constructor checks that the session
/// is usable and creates the command, before any hole runs; nothing is sent until a result method
/// of the query runs. When binding a hole fails, the handler releases its buffer and disposes the
/// command before the exception propagates. When a hole's own expression throws (the user's code,
/// evaluated before the handler sees the value), the handler never runs again: its pooled buffer
/// is left to the garbage collector and its command is not disposed. The command was never
/// executed, so it holds no connection; this trade-off is recorded in ADR-0006, Decision 3.
/// </para>
/// </remarks>
[InterpolatedStringHandler]
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct SqlQueryHandler
{
    /// <summary>A guess at the text a hole adds: a placeholder of up to three digits.</summary>
    private const int CharsPerHole = 4;

    private const int MinimumCapacity = 256;

    /// <summary>The message for a handler that holds no prepared query.</summary>
    internal const string NotPrepared =
        "The handler holds no prepared query: it is a default instance, or CreateSQLQuery already consumed it.";

    private SqlQuery? _query;
    private char[]? _text;
    private int _length;
    private int _holes;

    /// <summary>
    /// Starts a query of <paramref name="session"/>: checks that it is usable and creates the
    /// command, through <see cref="ISession.PrepareSQLQuery"/>.
    /// </summary>
    /// <param name="literalLength">The length of the literal text.</param>
    /// <param name="formattedCount">The number of holes.</param>
    /// <param name="session">The session that runs the query.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The session is discarded, or it returned no prepared query.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    /// <exception cref="NotSupportedException">
    /// The session cannot build native queries, as a fake that wraps no real session.
    /// </exception>
    public SqlQueryHandler(int literalLength, int formattedCount, ISession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        this = Start(literalLength, formattedCount, session.PrepareSQLQuery());
    }

    /// <summary>
    /// Starts a query of <paramref name="session"/>: checks that it is usable and creates the
    /// command, through <see cref="IStatelessSession.PrepareSQLQuery"/> (ADR-0033, Decision 1).
    /// </summary>
    /// <param name="literalLength">The length of the literal text.</param>
    /// <param name="formattedCount">The number of holes.</param>
    /// <param name="session">The stateless session that runs the query.</param>
    /// <exception cref="ArgumentNullException"><paramref name="session"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// The session is discarded, or it returned no prepared query.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The session is disposed.</exception>
    public SqlQueryHandler(int literalLength, int formattedCount, IStatelessSession session)
    {
        ArgumentNullException.ThrowIfNull(session);

        this = Start(literalLength, formattedCount, session.PrepareSQLQuery());
    }

    private SqlQueryHandler(SqlQuery query, char[] text)
    {
        _query = query;
        _text = text;
        _length = 0;
        _holes = 0;
    }

    private static SqlQueryHandler Start(
        int literalLength,
        int formattedCount,
        PreparedSqlQuery prepared
    ) =>
        new(
            prepared.Query
                ?? throw new InvalidOperationException(
                    "The session's PrepareSQLQuery returned no prepared query; a decorator must forward it to the session it wraps."
                ),
            ArrayPool<char>.Shared.Rent(
                Math.Max(MinimumCapacity, literalLength + (formattedCount * CharsPerHole))
            )
        );

    /// <summary>
    /// Gets a value indicating whether the handler holds a prepared query: <see langword="false"/>
    /// for a default instance, or one <see cref="ISession.CreateSQLQuery"/> already consumed.
    /// </summary>
    internal readonly bool IsPrepared => _query is not null;

    /// <summary>
    /// Appends literal SQL text. Calling it by hand is unsupported and gives up injection safety; the
    /// analyzers report CA1857 for a text that is no constant.
    /// </summary>
    /// <param name="value">The text.</param>
    public void AppendLiteral([ConstantExpected] string value) => Write(value);

    /// <summary>Appends a hole: binds <paramref name="value"/> as the next parameter.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a mapped entity, a component, claimed by two registrations, or an
    /// array or list of a registered type that cannot be bound, such as one of a type with a
    /// <see cref="byte"/> or <see cref="sbyte"/> provider.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// <typeparamref name="T"/> is a <see cref="Nullable{T}"/> outside the core's set that no value
    /// object registers; a hole of a concrete <c>X?</c> type takes the other overload instead.
    /// </exception>
    public void AppendFormatted<T>(T value)
    {
        var query = Building();

        try
        {
            query.Bind(value);
            WritePlaceholder(query.Placeholders);
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Appends a hole of a nullable value type: binds its value, or the NULL of
    /// <typeparamref name="T"/>, as the next parameter.
    /// </summary>
    /// <typeparam name="T">The underlying value type.</typeparam>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">
    /// <typeparamref name="T"/> is a component, or claimed by two registrations.
    /// </exception>
    public void AppendFormatted<T>(T? value)
        where T : struct
    {
        var query = Building();

        try
        {
            query.BindNullable(value);
            WritePlaceholder(query.Placeholders);
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Appends a mapped table or column, quoted by the session's dialect: text, never a parameter
    /// (ADR-0023, Decision 7). The compiler prefers this overload to <c>AppendFormatted&lt;T&gt;</c>
    /// for an argument of this type.
    /// </summary>
    /// <param name="name">The name, built from a shape the session's factory compiled.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="name"/> is <c>default</c>, or its shape is not one of the session factory's.
    /// </exception>
    public void AppendFormatted(MappedName name)
    {
        var query = Building();

        try
        {
            WriteMappedName(query.Names, name);
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Splices a fragment: writes its text, and appends each of its holes as a direct hole, so the
    /// numbering and the value conversions are those of this query (ADR-0042, Decision 2). The
    /// compiler prefers this overload to <c>AppendFormatted&lt;T&gt;</c> for an argument of this type.
    /// </summary>
    /// <param name="fragment">The fragment.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="fragment"/> is <c>default</c>, or one of its holes cannot bind, as a direct
    /// hole of its type could not.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// A hole of the fragment is a <see cref="Nullable{T}"/> that no value object registers.
    /// </exception>
    public void AppendFormatted(SqlFragment fragment)
    {
        _ = Building();

        try
        {
            foreach (var part in fragment.Content.Parts)
            {
                if (part is string text)
                {
                    Write(text);
                }
                else
                {
                    ((FragmentHole)part).AppendTo(ref this);
                }
            }
        }
        catch
        {
            Abandon();

            throw;
        }
    }

    /// <summary>
    /// Completes the query for <see cref="ISession.CreateSQLQuery"/> or
    /// <see cref="IStatelessSession.CreateSQLQuery"/> and clears the handler, so it cannot be
    /// consumed twice. The caller checked <see cref="IsPrepared"/>.
    /// </summary>
    /// <param name="origin">The session whose <c>CreateSQLQuery</c> consumes the handler.</param>
    /// <returns>The query, ready to run.</returns>
    /// <exception cref="InvalidOperationException">
    /// Another session prepared the query. Its command is disposed.
    /// </exception>
    internal SqlQuery Complete(IQueryOrigin origin)
    {
        var query = Building();
        var commandText = new string(_text!, 0, _length);

        Release();

        if (!query.IsPreparedBy(origin))
        {
            query.Abandon();

            throw new InvalidOperationException(
                "The query was prepared by another session. A session decorator must send PrepareSQLQuery and CreateSQLQuery to the same inner session."
            );
        }

        query.Ready(commandText);

        return query;
    }

    private void WriteMappedName(MappedNames names, MappedName name)
    {
        var shape = name.Shape
            ?? throw new InvalidOperationException(
                "default(MappedName) names nothing; create it with MappedName.Table, Column or Columns."
            );

        switch (name.Kind)
        {
            case MappedNameKind.Table:
                Write(names.TableOf(shape));

                break;
            case MappedNameKind.Column:
                WriteQualification(name.Alias);
                Write(names.ColumnOf(shape, name.Ordinal));

                break;
            default:
                if (name.Alias is null)
                {
                    Write(names.ColumnListOf(shape));
                }
                else
                {
                    WriteColumns(names.ColumnsOf(shape), name.Alias);
                }

                break;
        }
    }

    private void WriteColumns(string[] columns, string alias)
    {
        for (var ordinal = 0; ordinal < columns.Length; ordinal++)
        {
            if (ordinal > 0)
            {
                Write(", ");
            }

            WriteQualification(alias);
            Write(columns[ordinal]);
        }
    }

    /// <summary>Writes the alias and its dot, when there is an alias.</summary>
    private void WriteQualification(string? alias)
    {
        if (alias is null)
        {
            return;
        }

        Write(alias);
        Write(".");
    }

    private readonly SqlQuery Building() =>
        _query ?? throw new InvalidOperationException(NotPrepared);

    private void Write(string value)
    {
        _ = Building();
        EnsureCapacity(value.Length);
        value.CopyTo(_text.AsSpan(_length));
        _length += value.Length;
    }

    private void WritePlaceholder(PlaceholderStyle placeholders)
    {
        EnsureCapacity(PlaceholderWriter.MaxLength);
        _length += placeholders.WritePlaceholder(_text.AsSpan(_length), _holes);
        _holes++;
    }

    private void EnsureCapacity(int additional)
    {
        var text = _text!;

        if (text.Length - _length >= additional)
        {
            return;
        }

        var larger = ArrayPool<char>.Shared.Rent(Math.Max(text.Length * 2, _length + additional));

        text.AsSpan(0, _length).CopyTo(larger);
        _text = larger;
        ArrayPool<char>.Shared.Return(text);
    }

    /// <summary>Returns the buffer to the pool and clears the handler.</summary>
    private void Release()
    {
        var text = _text;

        this = default;

        if (text is not null)
        {
            ArrayPool<char>.Shared.Return(text);
        }
    }

    /// <summary>Releases the buffer and disposes the command of a query that will never run.</summary>
    private void Abandon()
    {
        var query = _query;

        Release();
        query?.Abandon();
    }
}
