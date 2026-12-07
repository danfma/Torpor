using System;
using System.Collections.Generic;
using NHibernate;
using NHibernate.SqlCommand;

namespace Torpor.NHibernateReference.Baskets;

/// <summary>Records the SQL a session sends, in order, so a test can assert which statements ran.</summary>
public sealed class StatementLog : EmptyInterceptor
{
    private readonly List<string> _statements = [];

    /// <summary>Gets the statements sent so far, lower-cased.</summary>
    public IReadOnlyList<string> Statements => _statements;

    /// <inheritdoc />
    public override SqlString OnPrepareStatement(SqlString sql)
    {
        _statements.Add(sql.ToString().ToLowerInvariant());

        return sql;
    }

    /// <summary>Finds the first statement that starts with a verb and mentions a table.</summary>
    /// <param name="verb">The lower-case start of the statement, such as <c>delete</c>.</param>
    /// <param name="table">The table it must mention; empty matches any.</param>
    /// <returns>The index of the statement, or -1.</returns>
    public int IndexOf(string verb, string table) =>
        _statements.FindIndex(sql =>
            sql.StartsWith(verb, StringComparison.Ordinal)
            && sql.Contains(table, StringComparison.Ordinal)
        );

    /// <summary>Forgets the statements sent so far.</summary>
    public void Clear() => _statements.Clear();

    /// <summary>Opens a session of a factory that reports to this log.</summary>
    /// <param name="sessions">The factory.</param>
    /// <returns>The session.</returns>
    public ISession Open(ISessionFactory sessions) =>
        sessions.WithOptions().Interceptor(this).OpenSession();
}
