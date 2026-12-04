using System;
using System.Data;
using System.Data.Common;
using NHibernate.Engine;
using NHibernate.SqlTypes;
using NHibernate.UserTypes;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// An NHibernate user type that stores an immutable value object in one column, the idiomatic way
/// to map value objects in NHibernate. Values cross NHibernate's API as <see cref="object"/>, so
/// they box; that is NHibernate's contract, not a choice of this mapping.
/// </summary>
/// <typeparam name="TDomain">The value object.</typeparam>
/// <typeparam name="TProvider">The type the reader returns for the column.</typeparam>
public abstract class ConvertedType<TDomain, TProvider>(DbType dbType) : IUserType
    where TDomain : struct
    where TProvider : notnull
{
    public SqlType[] SqlTypes { get; } = [new SqlType(dbType)];

    public Type ReturnedType => typeof(TDomain);

    public bool IsMutable => false;

    public new bool Equals(object? x, object? y) => object.Equals(x, y);

    public int GetHashCode(object x) => x.GetHashCode();

    public object? NullSafeGet(
        DbDataReader rs,
        string[] names,
        ISessionImplementor session,
        object owner
    )
    {
        var ordinal = rs.GetOrdinal(names[0]);

        return rs.IsDBNull(ordinal) ? null : FromProvider(rs.GetFieldValue<TProvider>(ordinal));
    }

    public void NullSafeSet(DbCommand cmd, object? value, int index, ISessionImplementor session) =>
        cmd.Parameters[index].Value = value is TDomain domain ? ToParameter(domain) : DBNull.Value;

    public object DeepCopy(object value) => value;

    public object Replace(object original, object target, object owner) => original;

    public object Assemble(object cached, object owner) => cached;

    public object Disassemble(object value) => value;

    protected abstract TDomain FromProvider(TProvider value);

    protected abstract object ToParameter(TDomain value);
}
