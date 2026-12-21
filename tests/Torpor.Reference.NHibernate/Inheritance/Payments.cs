using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>Account owning polymorphic payment collections.</summary>
public class Account
{
    public virtual Guid Id { get; set; }
    public virtual string Name { get; set; } = string.Empty;
    public virtual IList<Payment> Payments { get; set; } = [];
    public virtual IList<CardPayment> CardPayments { get; set; } = [];
}

/// <summary>Abstract root of the multi-level table-per-hierarchy payment model.</summary>
public abstract class Payment
{
    public virtual Guid Id { get; set; }
    public virtual decimal Amount { get; set; }
    public virtual Account? Account { get; set; }
}

/// <summary>Abstract intermediate subtype sharing a non-nullable provider column.</summary>
public abstract class ElectronicPayment : Payment
{
    public virtual string Provider { get; set; } = string.Empty;
}

/// <summary>Concrete intermediate subtype with its own non-nullable column.</summary>
public class CardPayment : ElectronicPayment
{
    public virtual string LastFour { get; set; } = string.Empty;
}

/// <summary>Concrete leaf subtype deriving from <see cref="CardPayment"/>.</summary>
public class CreditCardPayment : CardPayment
{
    public virtual int Installments { get; set; }
}

/// <summary>Concrete leaf subtype deriving from <see cref="ElectronicPayment"/>.</summary>
public class WirePayment : ElectronicPayment
{
    public virtual string Iban { get; set; } = string.Empty;
}
