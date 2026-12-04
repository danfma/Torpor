using System;
using System.Data;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// Reads and writes <c>timestamp with time zone</c> as <see cref="DateTimeOffset"/>. Since Npgsql 6
/// the reader returns a UTC <see cref="DateTime"/> for it, which NHibernate's built-in
/// <c>DateTimeOffset</c> type casts and fails on, so this type converts it.
/// </summary>
public sealed class TimestampType() : ConvertedType<DateTimeOffset, DateTime>(DbType.DateTimeOffset)
{
    protected override DateTimeOffset FromProvider(DateTime value) => new(value, TimeSpan.Zero);

    protected override object ToParameter(DateTimeOffset value) => value;
}
