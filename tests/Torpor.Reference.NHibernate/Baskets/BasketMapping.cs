using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Baskets;

/// <summary>
/// Maps <see cref="Basket"/> and <see cref="Item"/> by their private fields as a bag, with every
/// setting at NHibernate's default except the ones a <see cref="BasketVariant"/> names (inverse,
/// cascade) and <c>foreign-key="none"</c>, so a test can store rows freely.
/// </summary>
public static class BasketMapping
{
    /// <summary>The column that holds the foreign key in the items table.</summary>
    public const string KeyColumn = "basket_id";

    /// <summary>Creates the tables NHibernate's own schema export derives from the mapping.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="variant">The mapping variant.</param>
    public static void ExportSchema(string connectionString, BasketVariant variant) =>
        new SchemaExport(Configure(connectionString, variant)).Create(
            useStdOut: false,
            execute: true
        );

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="variant">The mapping variant.</param>
    /// <returns>The session factory, with NHibernate's default flush mode.</returns>
    public static ISessionFactory BuildSessionFactory(
        string connectionString,
        BasketVariant variant
    ) => Configure(connectionString, variant).BuildSessionFactory();

    private static Configuration Configure(string connectionString, BasketVariant variant)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<NpgsqlDriver>();
        });

        configuration.AddXmlString(Mapping(variant));

        return configuration;
    }

    private static string Mapping(BasketVariant variant)
    {
        var inverse = variant.Inverse ? "true" : "false";
        var reference = variant.ItemMapsBasket
            ? $"""<many-to-one name="_basket" class="Basket" column="{KeyColumn}" foreign-key="none" />"""
            : string.Empty;

        return $$"""
            <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                               namespace="Torpor.NHibernateReference.Baskets" default-access="field">
              <class name="Basket" table="{{variant.BasketTable}}" lazy="false">
                <id name="_id" column="id" type="Guid">
                  <generator class="assigned" />
                </id>
                <bag name="_items" inverse="{{inverse}}" cascade="{{variant.Cascade}}">
                  <key column="{{KeyColumn}}" />
                  <one-to-many class="Item" />
                </bag>
              </class>
              <class name="Item" table="{{variant.ItemTable}}" lazy="false">
                <id name="_id" column="id" type="Guid">
                  <generator class="assigned" />
                </id>
                {{reference}}
              </class>
            </hibernate-mapping>
            """;
    }
}
