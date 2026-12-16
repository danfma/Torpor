using NHibernate;
using NHibernate.Cfg;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Tool.hbm2ddl;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Maps the entities of the stateless-session observations by their private fields, with every
/// setting at NHibernate's default except <c>foreign-key="none"</c>. Its driver is the
/// <see cref="TracingNpgsqlDriver"/>, the only way to see what a stateless session generates.
/// </summary>
public static class StatelessMapping
{
    /// <summary>The table of the memos.</summary>
    public const string MemoTable = "stateless_memos";

    /// <summary>The table of the dossiers.</summary>
    public const string DossierTable = "stateless_dossiers";

    /// <summary>The table of the sheets.</summary>
    public const string SheetTable = "stateless_sheets";

    /// <summary>The table of the binders.</summary>
    public const string BinderTable = "stateless_binders";

    /// <summary>The table of the leaves.</summary>
    public const string LeafTable = "stateless_leaves";

    /// <summary>The column of the leaves that holds the binder's key.</summary>
    public const string BinderKeyColumn = "binder_id";

    // Dossier keeps NHibernate's default laziness, so a sheet's many-to-one is a proxy and the
    // dossier's bag is a lazy collection.
    private const string Mapping = $$"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.NHibernateReference.Stateless" default-access="field">
          <class name="Memo" table="{{MemoTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <property name="_title" column="title" type="string" not-null="true" />
            <property name="_body" column="body" type="string" />
            <property name="_priority" column="priority" type="int" not-null="true" />
          </class>
          <class name="Dossier" table="{{DossierTable}}">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <version name="_version" column="version" type="int" />
            <property name="_title" column="title" type="string" not-null="true" />
            <bag name="_sheets" inverse="true" cascade="all">
              <key column="dossier_id" />
              <one-to-many class="Sheet" />
            </bag>
          </class>
          <class name="Sheet" table="{{SheetTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <many-to-one name="_dossier" class="Dossier" column="dossier_id" foreign-key="none" />
          </class>
          <class name="Binder" table="{{BinderTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <bag name="_leaves" cascade="all">
              <key column="{{BinderKeyColumn}}" />
              <one-to-many class="Leaf" />
            </bag>
          </class>
          <class name="Leaf" table="{{LeafTable}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
          </class>
        </hibernate-mapping>
        """;

    /// <summary>Creates the tables NHibernate's schema export derives from the mapping.</summary>
    /// <param name="connectionString">The database.</param>
    public static void ExportSchema(string connectionString) =>
        new SchemaExport(Configure(connectionString)).Create(useStdOut: false, execute: true);

    /// <summary>Builds a session factory over the PostgreSQL database.</summary>
    /// <param name="connectionString">The database.</param>
    /// <param name="batchSize">The <c>adonet.batch_size</c> setting, or <see langword="null"/> to leave it unset.</param>
    /// <returns>The session factory.</returns>
    public static ISessionFactory BuildSessionFactory(
        string connectionString,
        int? batchSize = null
    ) => Configure(connectionString, batchSize).BuildSessionFactory();

    private static Configuration Configure(string connectionString, int? batchSize = null)
    {
        var configuration = new Configuration();

        configuration.DataBaseIntegration(database =>
        {
            database.ConnectionString = connectionString;
            database.Dialect<PostgreSQL83Dialect>();
            database.Driver<TracingNpgsqlDriver>();

            if (batchSize is { } size)
            {
                database.BatchSize = (short)size;
            }
        });

        configuration.AddXmlString(Mapping);

        return configuration;
    }
}
