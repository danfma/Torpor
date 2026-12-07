using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Versions;

/// <summary>
/// Maps <see cref="Ledger"/> with an <c>int</c> <c>version</c> by field and an inverse bag of
/// <see cref="Entry"/>, every other setting at NHibernate's default.
/// </summary>
public static class LedgerMapping
{
    /// <summary>The table of the ledgers.</summary>
    public const string LedgerTable = "ledgers";

    /// <summary>The table of the entries.</summary>
    public const string EntryTable = "ledger_entries";

    /// <summary>Creates the tables NHibernate's schema export derives from the mapping.</summary>
    /// <param name="connectionString">The database.</param>
    public static void ExportSchema(string connectionString) =>
        new SchemaExport(Configure(connectionString)).Create(useStdOut: false, execute: true);

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database.</param>
    /// <returns>The session factory.</returns>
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

    private const string Mapping = $$"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.NHibernateReference.Versions" default-access="field">
          <class name="Ledger" table="{{LedgerTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <version name="_version" column="version" type="int" />
            <property name="_name" column="name" />
            <bag name="_entries" inverse="true" cascade="all">
              <key column="ledger_id" />
              <one-to-many class="Entry" />
            </bag>
          </class>
          <class name="Entry" table="{{EntryTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <many-to-one name="_ledger" class="Ledger" column="ledger_id" foreign-key="none" />
          </class>
        </hibernate-mapping>
        """;
}
