using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Shipments;

/// <summary>
/// Maps <see cref="Shipment"/> and <see cref="Carrier"/> by their private fields, with every
/// many-to-one setting left at NHibernate's default except <c>foreign-key="none"</c>, so a test can
/// store a row whose carrier does not exist.
/// </summary>
public static class ShipmentMapping
{
    /// <summary>The table of the shipments.</summary>
    public const string ShipmentTable = "shipments";

    /// <summary>The table of the carriers.</summary>
    public const string CarrierTable = "carriers";

    // The many-to-one names no column, no lazy, no fetch and no not-found: those are the defaults observed.
    private const string Mapping = $$"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.NHibernateReference.Shipments" default-access="field">
          <class name="Carrier" table="{{CarrierTable}}">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <property name="_name" column="name" type="string" not-null="true" />
          </class>
          <class name="Shipment" table="{{ShipmentTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <many-to-one name="_carrier" class="Carrier" foreign-key="none" />
          </class>
        </hibernate-mapping>
        """;

    /// <summary>Creates the tables NHibernate's own schema export derives from the mapping.</summary>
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
