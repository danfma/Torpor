using System;
using System.Collections.Frozen;

namespace Torpor.Sql.Dialects;

public sealed partial class PostgreSqlDialect
{
    // The prefix PostgreSQL keeps for its own schemas and catalog objects.
    private const string ReservedPrefix = "pg_";

    // The types of pg_catalog in PostgreSQL 18, without those that start with pg_ and without the
    // array types, which are these with a leading underscore.
    private static readonly FrozenSet<string> CatalogTypes = (
        "aclitem any anyarray anycompatible anycompatiblearray anycompatiblemultirange "
        + "anycompatiblenonarray anycompatiblerange anyelement anyenum anymultirange anynonarray "
        + "anyrange bit bool box bpchar bytea char cid cidr circle cstring date datemultirange "
        + "daterange event_trigger fdw_handler float4 float8 gtsvector index_am_handler inet int2 "
        + "int2vector int4 int4multirange int4range int8 int8multirange int8range internal interval "
        + "json jsonb jsonpath language_handler line lseg macaddr macaddr8 money name numeric "
        + "nummultirange numrange oid oidvector path point polygon record refcursor regclass "
        + "regcollation regconfig regdictionary regnamespace regoper regoperator regproc "
        + "regprocedure regrole regtype table_am_handler text tid time timestamp timestamptz timetz "
        + "trigger tsm_handler tsmultirange tsquery tsrange tstzmultirange tstzrange tsvector "
        + "txid_snapshot unknown uuid varbit varchar void xid xid8 xml"
    )
        .Split(' ')
        .ToFrozenSet(StringComparer.Ordinal);

    // Not types of the catalog: the parser reads them, quoted or not, as an integer column with a
    // sequence, so a column would never get an enum of one of these names.
    private static readonly FrozenSet<string> SerialPseudoTypes =
        "smallserial serial2 serial serial4 bigserial serial8"
            .Split(' ')
            .ToFrozenSet(StringComparer.Ordinal);

    /// <inheritdoc />
    public bool IsCatalogTypeName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // PostgreSQL keeps the pg_ prefix for its catalog, whose row and array types start with it
        // or with _pg_.
        return IsCatalogRelationName(name)
            || name.StartsWith("_pg_", StringComparison.Ordinal)
            || CatalogTypes.Contains(name)
            || SerialPseudoTypes.Contains(name)
            || (name.StartsWith('_') && CatalogTypes.Contains(name[1..]));
    }

    /// <inheritdoc />
    public bool IsCatalogRelationName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return name.StartsWith(ReservedPrefix, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public bool IsReservedSchemaName(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // information_schema exists in every database, so CREATE SCHEMA IF NOT EXISTS would pass
        // and the tables would land among the standard's views.
        return name.StartsWith(ReservedPrefix, StringComparison.Ordinal)
            || string.Equals(name, "information_schema", StringComparison.Ordinal);
    }

    /// <inheritdoc />
    /// <remarks>
    /// Only <c>public</c>: <c>CREATE SCHEMA IF NOT EXISTS</c> needs <c>CREATE</c> on the database
    /// even when the schema exists, and PostgreSQL creates <c>public</c> in every new database.
    /// </remarks>
    public bool IsBuiltInSchema(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        // Ordinal: the script quotes names, so "Public" is another schema.
        return string.Equals(name, "public", StringComparison.Ordinal);
    }
}
