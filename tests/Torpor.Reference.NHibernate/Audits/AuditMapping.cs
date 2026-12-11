using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Audits;

/// <summary>
/// Maps <see cref="AuditRecord"/> by its private fields with <c>mutable="false"</c>, every other
/// setting at NHibernate's default.
/// </summary>
public static class AuditMapping
{
    /// <summary>The table of the audit records.</summary>
    public const string Table = "audit_records";

    private const string Mapping = $$"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.NHibernateReference.Audits" default-access="field">
          <class name="AuditRecord" table="{{Table}}" lazy="false" mutable="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <property name="_message" column="message" type="string" not-null="true" />
          </class>
        </hibernate-mapping>
        """;

    /// <summary>Creates the table NHibernate's schema export derives from the mapping.</summary>
    /// <param name="connectionString">The database.</param>
    public static void ExportSchema(string connectionString) =>
        new SchemaExport(Configure(connectionString)).Create(useStdOut: false, execute: true);

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database; NHibernate opens its own Npgsql connections.</param>
    /// <returns>The session factory, with NHibernate's default flush mode.</returns>
    public static ISessionFactory BuildSessionFactory(string connectionString) =>
        Configure(connectionString).BuildSessionFactory();

    private static Configuration Configure(string connectionString)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        configuration.AddXmlString(Mapping);

        return configuration;
    }
}
