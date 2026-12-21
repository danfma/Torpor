using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Mapping.ByCode;
using NHibernate.Mapping.ByCode.Conformist;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.ElementCollections;

public sealed record WorkOrderVariant(
    string OrderTable,
    string TagsTable,
    string FlagsTable,
    string AllocationsTable,
    bool OptimisticLock
)
{
    public static readonly WorkOrderVariant Default = new(
        "ec_orders",
        "ec_order_tags",
        "ec_order_flags",
        "ec_order_allocations",
        OptimisticLock: true
    );

    public static readonly WorkOrderVariant NoOptLock = new(
        "ec_nolock_orders",
        "ec_nolock_order_tags",
        "ec_nolock_order_flags",
        "ec_nolock_order_allocations",
        OptimisticLock: false
    );
}

public static class WorkOrderMapping
{
    public static void ExportSchema(string connectionString, WorkOrderVariant variant) =>
        new SchemaExport(Configure(connectionString, variant)).Create(
            useStdOut: false,
            execute: true
        );

    public static ISessionFactory BuildSessionFactory(
        string connectionString,
        WorkOrderVariant variant
    ) => Configure(connectionString, variant).BuildSessionFactory();

    private static Configuration Configure(string connectionString, WorkOrderVariant variant)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        var mapper = new ModelMapper();

        mapper.AddMapping(new WorkOrderMap(variant));
        configuration.AddMapping(mapper.CompileMappingForAllExplicitlyAddedEntities());

        return configuration;
    }

    private sealed class WorkOrderMap : ClassMapping<WorkOrder>
    {
        public WorkOrderMap(WorkOrderVariant variant)
        {
            Table(variant.OrderTable);
            Lazy(false);

            Id(
                x => x.Id,
                m =>
                {
                    m.Column("id");
                    m.Generator(Generators.Assigned);
                }
            );

            Version(x => x.Version, m => m.Column("version"));

            Property(
                x => x.Code,
                m =>
                {
                    m.Column("code");
                    m.NotNullable(true);
                }
            );

            Bag(
                x => x.Tags,
                c =>
                {
                    c.Table(variant.TagsTable);
                    c.Key(k => k.Column("work_order_id"));
                    c.OptimisticLock(variant.OptimisticLock);
                },
                r =>
                    r.Element(e =>
                    {
                        e.Column("tag");
                        e.NotNullable(true);
                    })
            );

            Bag(
                x => x.Flags,
                c =>
                {
                    c.Table(variant.FlagsTable);
                    c.Key(k => k.Column("work_order_id"));
                    c.OptimisticLock(variant.OptimisticLock);
                },
                r =>
                    r.Element(e =>
                    {
                        e.Column("flag");
                        e.NotNullable(true);
                    })
            );

            Bag(
                x => x.Allocations,
                c =>
                {
                    c.Table(variant.AllocationsTable);
                    c.Key(k => k.Column("work_order_id"));
                    c.OptimisticLock(variant.OptimisticLock);
                },
                r =>
                    r.Component(comp =>
                    {
                        comp.Property(
                            a => a.AccountCode,
                            m =>
                            {
                                m.Column("account_code");
                                m.NotNullable(true);
                            }
                        );

                        comp.Property(
                            a => a.Amount,
                            m =>
                            {
                                m.Column("amount");
                                m.NotNullable(true);
                            }
                        );

                        comp.Property(a => a.Note, m => m.Column("note"));
                    })
            );
        }
    }
}
