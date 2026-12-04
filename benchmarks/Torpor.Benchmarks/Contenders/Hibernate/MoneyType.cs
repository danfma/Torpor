using System;
using System.Data.Common;
using NHibernate;
using NHibernate.Engine;
using NHibernate.Type;
using NHibernate.UserTypes;
using Ordering.Domain.Pricing;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// Stores <see cref="Money"/> in two columns (amount, currency), NHibernate's idiomatic mapping of
/// an immutable multi-column value object.
/// </summary>
public sealed class MoneyType : ICompositeUserType
{
    public string[] PropertyNames { get; } = ["Amount", "Currency"];

    public IType[] PropertyTypes { get; } = [NHibernateUtil.Decimal, NHibernateUtil.String];

    public Type ReturnedClass => typeof(Money);

    public bool IsMutable => false;

    public object? GetPropertyValue(object component, int property)
    {
        var money = (Money)component;

        return property == 0 ? money.Amount : money.Currency.Value;
    }

    public void SetPropertyValue(object component, int property, object value) =>
        throw new InvalidOperationException("Money is immutable.");

    public new bool Equals(object? x, object? y) => object.Equals(x, y);

    public int GetHashCode(object x) => x.GetHashCode();

    public object? NullSafeGet(
        DbDataReader dr,
        string[] names,
        ISessionImplementor session,
        object owner
    )
    {
        var amount = dr.GetOrdinal(names[0]);
        var currency = dr.GetOrdinal(names[1]);

        return dr.IsDBNull(amount)
            ? null
            : Money.From(dr.GetDecimal(amount), CurrencyCode.From(dr.GetString(currency)));
    }

    public void NullSafeSet(
        DbCommand cmd,
        object? value,
        int index,
        bool[] settable,
        ISessionImplementor session
    )
    {
        var money = value is Money present ? present : (Money?)null;
        var parameter = index;

        if (settable[0])
        {
            cmd.Parameters[parameter++].Value = money is { } amount ? amount.Amount : DBNull.Value;
        }

        if (settable[1])
        {
            cmd.Parameters[parameter].Value = money is { } currency
                ? currency.Currency.Value
                : DBNull.Value;
        }
    }

    public object DeepCopy(object value) => value;

    public object Disassemble(object value, ISessionImplementor session) => value;

    public object Assemble(object cached, ISessionImplementor session, object owner) => cached;

    public object Replace(
        object original,
        object target,
        ISessionImplementor session,
        object owner
    ) => original;
}
