using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Mapping.ByCode;
using NHibernate.Mapping.ByCode.Conformist;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.ManyToMany;

public sealed record CourseTagVariant(
    string CourseTable,
    string TagTable,
    string JoinTable,
    bool OptimisticLock
)
{
    public static readonly CourseTagVariant Default = new(
        "m2m_courses",
        "m2m_tags",
        "m2m_course_tags",
        OptimisticLock: true
    );

    public static readonly CourseTagVariant NoOptLock = new(
        "m2m_nolock_courses",
        "m2m_nolock_tags",
        "m2m_nolock_course_tags",
        OptimisticLock: false
    );

    public static readonly CourseTagVariant PrimaryKeyed = new(
        "m2m_pk_courses",
        "m2m_pk_tags",
        "m2m_pk_course_tags",
        OptimisticLock: true
    );
}

public static class CourseTagMapping
{
    public static void ExportSchema(string connectionString, CourseTagVariant variant) =>
        new SchemaExport(Configure(connectionString, variant)).Create(
            useStdOut: false,
            execute: true
        );

    public static ISessionFactory BuildSessionFactory(
        string connectionString,
        CourseTagVariant variant
    ) => Configure(connectionString, variant).BuildSessionFactory();

    private static Configuration Configure(string connectionString, CourseTagVariant variant)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        var mapper = new ModelMapper();

        mapper.AddMapping(new CourseMap(variant));
        mapper.AddMapping(new TagMap(variant));

        configuration.AddMapping(mapper.CompileMappingForAllExplicitlyAddedEntities());

        return configuration;
    }

    private sealed class CourseMap : ClassMapping<Course>
    {
        public CourseMap(CourseTagVariant variant)
        {
            Table(variant.CourseTable);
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
                x => x.Title,
                m =>
                {
                    m.Column("title");
                    m.NotNullable(true);
                }
            );

            Bag(
                x => x.Tags,
                c =>
                {
                    c.Table(variant.JoinTable);
                    c.Key(k => k.Column("course_id"));
                    c.Inverse(false);
                    c.Cascade(Cascade.Persist);
                    c.OptimisticLock(variant.OptimisticLock);
                },
                r => r.ManyToMany(m => m.Column("tag_id"))
            );
        }
    }

    private sealed class TagMap : ClassMapping<Tag>
    {
        public TagMap(CourseTagVariant variant)
        {
            Table(variant.TagTable);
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
                x => x.Name,
                m =>
                {
                    m.Column("name");
                    m.NotNullable(true);
                }
            );

            Bag(
                x => x.Courses,
                c =>
                {
                    c.Table(variant.JoinTable);
                    c.Key(k => k.Column("tag_id"));
                    c.Inverse(true);
                },
                r => r.ManyToMany(m => m.Column("course_id"))
            );
        }
    }
}
