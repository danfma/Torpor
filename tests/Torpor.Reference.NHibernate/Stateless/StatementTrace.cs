using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// The statements a stateless session generates, in order, lower-cased, each with what an optional
/// probe read at the moment the statement was generated (the in-memory version of an instance, for
/// instance). A stateless session takes no interceptor, so <see cref="TracingNpgsqlDriver"/> feeds it.
/// </summary>
/// <param name="probe">Reads the value to record with each statement, or <see langword="null"/> for none.</param>
public sealed class StatementTrace(Func<int>? probe = null)
{
    private readonly List<string> _statements = [];
    private readonly List<int> _observed = [];

    /// <summary>Gets the statements generated so far.</summary>
    public IReadOnlyList<string> Statements => _statements;

    /// <summary>Gets what the probe read with each statement, in the same order.</summary>
    public IReadOnlyList<int> Observed => _observed;

    /// <summary>Records a statement.</summary>
    /// <param name="sql">The statement.</param>
    public void Record(string sql)
    {
        _statements.Add(sql.ToLowerInvariant());
        _observed.Add(probe?.Invoke() ?? 0);
    }

    /// <summary>Forgets the statements generated so far.</summary>
    public void Clear()
    {
        _statements.Clear();
        _observed.Clear();
    }
}
