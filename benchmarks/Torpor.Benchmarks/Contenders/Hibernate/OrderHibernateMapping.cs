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

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database; NHibernate opens its own Npgsql connections.</param>
    public static ISessionFactory BuildSessionFactory(string connectionString)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        configuration.AddXmlString(Mapping);

        return configuration.BuildSessionFactory();
    }
}
