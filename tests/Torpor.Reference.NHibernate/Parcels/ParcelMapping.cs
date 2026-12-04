using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;

namespace Torpor.Reference.NHibernate.Parcels;

/// <summary>
/// Maps <see cref="Parcel"/> to the <c>parcels</c> table through its private fields, with an
/// assigned identifier, the dialect and driver of the benchmark contender.
/// </summary>
public static class ParcelMapping
{
    /// <summary>The table, also the query space NHibernate uses for the entity.</summary>
    public const string Table = "parcels";

    /// <summary>A table no parcel is written to, for a query synchronized on another space.</summary>
    public const string UnrelatedTable = "couriers";

    /// <summary>Creates both tables.</summary>
    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS parcels (id uuid PRIMARY KEY, label text NOT NULL);
        CREATE TABLE IF NOT EXISTS couriers (id uuid PRIMARY KEY);
        """;

    private const string Mapping = """
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.Reference.NHibernate.Parcels" default-access="field" default-lazy="false">
          <class name="Parcel" table="parcels" lazy="false" dynamic-update="true">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <property name="_label" column="label" type="string" not-null="true" />
          </class>
        </hibernate-mapping>
        """;

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database; NHibernate opens its own Npgsql connections.</param>
    /// <returns>The session factory, with NHibernate's default flush mode.</returns>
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
