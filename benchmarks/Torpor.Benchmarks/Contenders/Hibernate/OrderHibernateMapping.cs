using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// Maps <c>Order</c> to the same table and columns as the Torpor mapping. NHibernate reads and
/// writes the private fields (<c>access="field"</c>), the class is not lazy (it is sealed, so no
/// proxy), and <c>dynamic-update</c> writes only the changed columns, like Torpor.
/// </summary>
public static class OrderHibernateMapping
{
    private const string Types = "Torpor.Benchmarks.Contenders.Hibernate";

    private const string Mapping = $"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Ordering.Domain"
                           namespace="Ordering.Domain.Orders" default-access="field" default-lazy="false">
          <class name="Order" table="orders" lazy="false" dynamic-update="true">
            <id name="_id" column="id" type="{Types}.OrderIdType, Torpor.Benchmarks">
              <generator class="assigned" />
            </id>
            <property name="Number" access="backfield" column="number" not-null="true"
                      type="{Types}.OrderNumberType, Torpor.Benchmarks" />
            <property name="_status" column="status" not-null="true"
                      type="{Types}.OrderStatusType, Torpor.Benchmarks" />
            <property name="_notes" column="notes" type="string" />
            <property name="_placedAt" column="placed_at"
                      type="{Types}.TimestampType, Torpor.Benchmarks" />
            <property name="_version" column="version" type="int" not-null="true" />
            <property name="_total" type="{Types}.MoneyType, Torpor.Benchmarks">
              <column name="total_amount" not-null="true" />
              <column name="total_currency" not-null="true" />
            </property>
          </class>
        </hibernate-mapping>
        """;

    // The mapping of the stateless write benchmarks: every column Torpor writes (customer_id too), and
    // the version as a version, so an update checks it and advances it as Torpor's does. Kept apart
    // from the mapping above, whose measurements it must not change.
    private const string WriteMapping = $"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Ordering.Domain"
                           namespace="Ordering.Domain.Orders" default-access="field" default-lazy="false">
          <class name="Order" table="orders" lazy="false">
            <id name="_id" column="id" type="{Types}.OrderIdType, Torpor.Benchmarks">
              <generator class="assigned" />
            </id>
            <version name="_version" column="version" type="int" />
            <property name="Number" access="backfield" column="number" not-null="true"
                      type="{Types}.OrderNumberType, Torpor.Benchmarks" />
            <property name="_status" column="status" not-null="true"
                      type="{Types}.OrderStatusType, Torpor.Benchmarks" />
            <property name="_notes" column="notes" type="string" />
            <property name="_placedAt" column="placed_at"
                      type="{Types}.TimestampType, Torpor.Benchmarks" />
            <property name="_total" type="{Types}.MoneyType, Torpor.Benchmarks">
              <column name="total_amount" not-null="true" />
              <column name="total_currency" not-null="true" />
            </property>
            <property name="_customer" column="customer_id"
                      type="{Types}.CustomerReferenceType, Torpor.Benchmarks" />
          </class>
        </hibernate-mapping>
        """;

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database; NHibernate opens its own Npgsql connections.</param>
    public static ISessionFactory BuildSessionFactory(string connectionString) =>
        Build(connectionString, Mapping, null);

    /// <summary>
    /// Builds the session factory of the stateless write benchmarks: a version check on every update,
    /// every column mapped, and, when <paramref name="batchSize"/> is given, <c>adonet.batch_size</c>
    /// set to it and <c>adonet.batch_versioned_data</c> on. A stateless session batches only with the
    /// first, and NHibernate batches the writes of a versioned entity (every update here) only with the
    /// second.
    /// </summary>
    /// <param name="connectionString">The database; NHibernate opens its own Npgsql connections.</param>
    /// <param name="batchSize">The batch size, or <see langword="null"/> to leave NHibernate unbatched.</param>
    /// <param name="generateStatistics">
    /// Whether the factory counts what it prepares, which the host's check reads to prove a batch is
    /// sent; never for a measured contender, whose time it would change.
    /// </param>
    public static ISessionFactory BuildStatelessWriteFactory(
        string connectionString,
        short? batchSize,
        bool generateStatistics = false
    ) => Build(connectionString, WriteMapping, batchSize, generateStatistics);

    private static ISessionFactory Build(
        string connectionString,
        string mapping,
        short? batchSize,
        bool generateStatistics = false
    )
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();

            if (batchSize is { } size)
            {
                database.BatchSize = size;
            }
        });

        if (batchSize is not null)
        {
            configuration.SetProperty(Environment.BatchVersionedData, "true");
        }

        if (generateStatistics)
        {
            configuration.SetProperty(Environment.GenerateStatistics, "true");
        }

        configuration.AddXmlString(mapping);

        return configuration.BuildSessionFactory();
    }
}
