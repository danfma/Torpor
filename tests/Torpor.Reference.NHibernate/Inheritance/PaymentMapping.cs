using System.Collections.Generic;
using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Mapping.ByCode;
using NHibernate.Mapping.ByCode.Conformist;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>
/// Maps the multi-level payment hierarchy via NHibernate 5.7.1 mapping-by-code
/// (<see cref="ClassMapping{T}"/> + <see cref="SubclassMapping{T}"/>).
/// </summary>
public static class PaymentMapping
{
    public const string AccountTable = "inh_accounts";
    public const string PaymentTable = "inh_payments";
    public const string DiscriminatorColumn = "payment_kind";
    public const string AccountForeignKey = "account_id";

    public static void ExportSchema(string connectionString) =>
        new SchemaExport(Configure(connectionString, forceSubclassNotNull: false)).Create(
            useStdOut: false,
            execute: true
        );

    public static ISessionFactory BuildSessionFactory(string connectionString) =>
        Configure(connectionString, forceSubclassNotNull: false).BuildSessionFactory();

    public static IReadOnlyList<string> GenerateDdl(
        string connectionString,
        bool forceSubclassNotNull
    )
    {
        var statements = new List<string>();

        new SchemaExport(Configure(connectionString, forceSubclassNotNull)).Create(
            statements.Add,
            execute: false
        );

        return statements;
    }

    private static Configuration Configure(string connectionString, bool forceSubclassNotNull)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        var mapper = new ModelMapper();

        mapper.AddMapping<AccountMap>();
        mapper.AddMapping<PaymentMap>();
        mapper.AddMapping(new ElectronicPaymentMap(forceSubclassNotNull));
        mapper.AddMapping(new CardPaymentMap(forceSubclassNotNull));
        mapper.AddMapping(new CreditCardPaymentMap(forceSubclassNotNull));
        mapper.AddMapping(new WirePaymentMap(forceSubclassNotNull));

        configuration.AddMapping(mapper.CompileMappingForAllExplicitlyAddedEntities());

        return configuration;
    }

    private sealed class AccountMap : ClassMapping<Account>
    {
        public AccountMap()
        {
            Table(AccountTable);
            Lazy(false);
            Id(
                x => x.Id,
                m =>
                {
                    m.Column("id");
                    m.Generator(Generators.Assigned);
                }
            );
            Property(
                x => x.Name,
                m =>
                {
                    m.Column("name");
                    m.NotNullable(true);
                }
            );
            Bag(
                x => x.Payments,
                c =>
                {
                    c.Key(k => k.Column(AccountForeignKey));
                    c.Inverse(true);
                },
                r => r.OneToMany()
            );
            Bag(
                x => x.CardPayments,
                c =>
                {
                    c.Key(k => k.Column(AccountForeignKey));
                    c.Inverse(true);
                },
                r => r.OneToMany()
            );
        }
    }

    private sealed class PaymentMap : ClassMapping<Payment>
    {
        public PaymentMap()
        {
            Table(PaymentTable);
            Lazy(false);
            Id(
                x => x.Id,
                m =>
                {
                    m.Column("id");
                    m.Generator(Generators.Assigned);
                }
            );
            Discriminator(d =>
            {
                d.Column(DiscriminatorColumn);
                d.Type(NHibernateUtil.String);
                d.NotNullable(true);
                d.Force(true);
            });
            Property(
                x => x.Amount,
                m =>
                {
                    m.Column("amount");
                    m.NotNullable(true);
                }
            );
            ManyToOne(x => x.Account, m => m.Column(AccountForeignKey));
        }
    }

    private sealed class ElectronicPaymentMap : SubclassMapping<ElectronicPayment>
    {
        public ElectronicPaymentMap(bool forceNotNull) =>
            Property(
                x => x.Provider,
                m =>
                {
                    m.Column("provider");
                    if (forceNotNull)
                    {
                        m.NotNullable(true);
                    }
                }
            );
    }

    private sealed class CardPaymentMap : SubclassMapping<CardPayment>
    {
        public CardPaymentMap(bool forceNotNull)
        {
            DiscriminatorValue("card");
            Property(
                x => x.LastFour,
                m =>
                {
                    m.Column("last_four");
                    if (forceNotNull)
                    {
                        m.NotNullable(true);
                    }
                }
            );
        }
    }

    private sealed class CreditCardPaymentMap : SubclassMapping<CreditCardPayment>
    {
        public CreditCardPaymentMap(bool forceNotNull)
        {
            DiscriminatorValue("credit_card");
            Property(
                x => x.Installments,
                m =>
                {
                    m.Column("installments");
                    if (forceNotNull)
                    {
                        m.NotNullable(true);
                    }
                }
            );
        }
    }

    private sealed class WirePaymentMap : SubclassMapping<WirePayment>
    {
        public WirePaymentMap(bool forceNotNull)
        {
            DiscriminatorValue("wire");
            Property(
                x => x.Iban,
                m =>
                {
                    m.Column("iban");
                    if (forceNotNull)
                    {
                        m.NotNullable(true);
                    }
                }
            );
        }
    }
}
