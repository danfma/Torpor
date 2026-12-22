using System;

namespace Torpor.Sql;

/// <summary>
/// The database-agnostic, immutable description of the table an entity is stored in: the table
/// name, the columns in shape order (the ordinals an <see cref="IColumnMap"/> maps to reader
/// ordinals), and the key columns.
/// </summary>
/// <remarks>
/// It lives in <c>Torpor.Sql</c> because it is the relational vocabulary shared by the generated
/// persistence (which produces it) and the core's entity statements (<c>EntityStatementSyntax</c>
/// builds the select, insert and update syntax from it, and a dialect renders that syntax).
/// <c>Torpor.Mapping</c> is the user-facing mapping DSL and stays unaware of it. The key is a list
/// of ordinals so a composite key does not need a new shape; the entity statements already compare
/// every key column.
/// </remarks>
public sealed class EntityShape
{
    private readonly string[] _columns;
    private readonly int[] _keyOrdinals;

    private KeyColumns? _keyColumns;

    private EntityShape(
        TableName table,
        string[] columns,
        int[] keyOrdinals,
        int versionOrdinal,
        int tenantOrdinal,
        Type? tenantProviderType,
        bool isVersionGenerated,
        bool isMutable,
        int rootColumnCount,
        int discriminatorOrdinal
    )
    {
        Table = table;
        _columns = columns;
        _keyOrdinals = keyOrdinals;
        VersionOrdinal = versionOrdinal;
        TenantOrdinal = tenantOrdinal;
        TenantProviderType = tenantProviderType;
        IsVersionGenerated = isVersionGenerated;
        IsMutable = isMutable;
        RootColumnCount = rootColumnCount;
        DiscriminatorOrdinal = discriminatorOrdinal;
    }

    /// <summary>Gets the table, with its schema if it has one.</summary>
    public TableName Table { get; }

    /// <summary>Gets the number of columns.</summary>
    public int ColumnCount => _columns.Length;

    /// <summary>
    /// Gets the number of columns declared by the root entity (equals <see cref="ColumnCount"/>
    /// for flat entities; equals <see cref="DiscriminatorOrdinal"/> for table-per-hierarchy shapes).
    /// </summary>
    public int RootColumnCount { get; }

    /// <summary>
    /// Gets the ordinal of the discriminator column for a table-per-hierarchy shape (ADR-0034),
    /// or <c>-1</c> for a flat entity.
    /// </summary>
    public int DiscriminatorOrdinal { get; }

    /// <summary>Gets the column names, unquoted, in hydrate ordinal order.</summary>
    public ReadOnlySpan<string> Columns => _columns;

    /// <summary>Gets the ordinals, into <see cref="Columns"/>, of the key columns, in key order.</summary>
    public ReadOnlySpan<int> KeyOrdinals => _keyOrdinals;

    /// <summary>
    /// Gets the ordinal of the version column (ADR-0010), or -1 when the table has none. An update and a
    /// delete of a versioned table check it, and an update sets the next value.
    /// </summary>
    internal int VersionOrdinal { get; }

    /// <summary>Gets a value indicating whether the table has a version column.</summary>
    public bool IsVersioned => VersionOrdinal >= 0;

    /// <summary>
    /// Gets a value indicating whether the database sets the version (ADR-0016): an insert and an
    /// update leave it out of their column lists and return it, and the version check compares the
    /// value the entity holds. Always <see langword="false"/> for a shape with no version.
    /// </summary>
    public bool IsVersionGenerated { get; }

    /// <summary>
    /// Gets a value indicating whether the session ever updates the entity: <see langword="false"/>
    /// for an entity mapped <c>Mutable(false)</c> (ADR-0032, Decision 7), whose every instance is
    /// read-only, loaded or added, so it keeps no snapshot and is never dirty-checked or updated. It is
    /// still inserted and deleted.
    /// </summary>
    public bool IsMutable { get; }

    /// <summary>Gets the tenant column ordinal, or -1 for a global entity.</summary>
    public int TenantOrdinal { get; }

    /// <summary>Gets the canonical tenant provider type, or null for a global entity.</summary>
    public Type? TenantProviderType { get; }

    /// <summary>Gets whether the shape requires column ownership.</summary>
    public bool IsTenantScoped => TenantOrdinal >= 0;

    /// <summary>
    /// Gets the columns that hold the key of the owner of a key-owning collection (ADR-0019), in key
    /// order, or <see langword="null"/>: only those the child does not map itself (ADR-0026). They are
    /// not among <see cref="Columns"/>: only the statements of the child see them (the <c>INSERT</c>
    /// appends them, the array select of the collection selects them), and no ordinal, hydration or
    /// change set does.
    /// </summary>
    internal KeyColumns? OwnerKeyColumns { get; private set; }

    /// <summary>Gets the names of the key columns, in key order (ADR-0026).</summary>
    internal KeyColumns KeyColumns => _keyColumns ??= KeyColumnsOf(_columns, _keyOrdinals);

    /// <summary>Gets the name of the column at <paramref name="ordinal"/>.</summary>
    /// <param name="ordinal">The zero-based hydrate ordinal.</param>
    /// <returns>The unquoted column name.</returns>
    public string ColumnAt(int ordinal) => _columns[ordinal];

    /// <summary>
    /// Returns this shape with the column of its owner's key (ADR-0019): the same table, columns,
    /// ordinals, key, version and tenant, so every reader and the criteria keep seeing the mapped
    /// columns only.
    /// </summary>
    /// <param name="columns">The columns, in key order; none is a column of the shape (nor differs from one only in letter case).</param>
    /// <returns>A shape whose <see cref="OwnerKeyColumns"/> are <paramref name="columns"/>.</returns>
    /// <exception cref="ArgumentException">No column, a blank one, one that is a column of the shape, or the shape has an owner key already.</exception>
    internal EntityShape WithOwnerKey(params ReadOnlySpan<string> columns)
    {
        if (columns.IsEmpty)
        {
            throw new ArgumentException("An owner key needs at least one column.", nameof(columns));
        }

        if (OwnerKeyColumns is not null)
        {
            throw new ArgumentException(
                $"Table '{Table}' has the owner key columns {OwnerKeyColumns} already; a child has one owner key.",
                nameof(columns)
            );
        }

        foreach (var column in columns)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(column);

            if (IndexIgnoringCase(_columns, column, _columns.Length) >= 0)
            {
                throw new ArgumentException(
                    $"The owner key column '{column}' is a column of table '{Table}' (or differs from one only in letter case).",
                    nameof(columns)
                );
            }
        }

        var copy = (EntityShape)MemberwiseClone();

        copy.OwnerKeyColumns = KeyColumns.Of(columns);

        return copy;
    }

    /// <summary>Creates a validated shape.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">The column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names. Each must be one of <paramref name="columns"/>.</param>
    /// <returns>The shape.</returns>
    /// <exception cref="ArgumentException">
    /// The table is <c>default</c>, a column name is blank, a name is duplicated, two names differ
    /// only in letter case, there is no column or no key, or a key column is not a column.
    /// </exception>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns
    ) => Create(table, columns, keyColumns, versionColumn: null);

    /// <summary>Creates a validated shape of a table with an optional version column (ADR-0010).</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">The column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names. Each must be one of <paramref name="columns"/>.</param>
    /// <param name="versionColumn">The version column, one of <paramref name="columns"/> and not a key column; <see langword="null"/> for none.</param>
    /// <returns>The shape.</returns>
    /// <exception cref="ArgumentException">
    /// As <see cref="Create(TableName, ReadOnlySpan{string}, ReadOnlySpan{string})"/>, or the version column is blank, not a column or a key column.
    /// </exception>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns,
        string? versionColumn
    ) => Create(table, columns, keyColumns, versionColumn, null, null);

    /// <summary>Creates a validated shape with optional canonical Guid tenant ownership.</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">Column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names.</param>
    /// <param name="versionColumn">An optional version column.</param>
    /// <param name="tenantColumn">An optional tenant column, distinct from key and version.</param>
    /// <param name="tenantProviderType">Guid when a tenant column is supplied; null otherwise.</param>
    /// <returns>The immutable shape.</returns>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns,
        string? versionColumn,
        string? tenantColumn,
        Type? tenantProviderType
    ) =>
        Create(
            table,
            columns,
            keyColumns,
            versionColumn,
            tenantColumn,
            tenantProviderType,
            versionGenerated: false
        );

    /// <summary>Creates a validated shape whose version may be generated by the database (ADR-0016).</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">Column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names.</param>
    /// <param name="versionColumn">An optional version column.</param>
    /// <param name="tenantColumn">An optional tenant column, distinct from key and version.</param>
    /// <param name="tenantProviderType">Guid when a tenant column is supplied; null otherwise.</param>
    /// <param name="versionGenerated">Whether the database sets the version; it requires a version column.</param>
    /// <returns>The immutable shape.</returns>
    /// <exception cref="ArgumentException">
    /// As the other overloads, or <paramref name="versionGenerated"/> without a version column.
    /// </exception>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns,
        string? versionColumn,
        string? tenantColumn,
        Type? tenantProviderType,
        bool versionGenerated
    ) =>
        Create(
            table,
            columns,
            keyColumns,
            versionColumn,
            tenantColumn,
            tenantProviderType,
            versionGenerated,
            mutable: true
        );

    /// <summary>Creates a validated shape of an entity the session may never update (ADR-0032, Decision 7).</summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">Column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names.</param>
    /// <param name="versionColumn">An optional version column.</param>
    /// <param name="tenantColumn">An optional tenant column, distinct from key and version.</param>
    /// <param name="tenantProviderType">Guid when a tenant column is supplied; null otherwise.</param>
    /// <param name="versionGenerated">Whether the database sets the version; it requires a version column.</param>
    /// <param name="mutable">
    /// Whether the session updates the entity; <see langword="false"/> for one mapped
    /// <c>Mutable(false)</c>, every instance of which is read-only. The other overloads pass
    /// <see langword="true"/>.
    /// </param>
    /// <returns>The immutable shape.</returns>
    /// <exception cref="ArgumentException">
    /// As the other overloads, or <paramref name="versionGenerated"/> without a version column.
    /// </exception>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns,
        string? versionColumn,
        string? tenantColumn,
        Type? tenantProviderType,
        bool versionGenerated,
        bool mutable
    ) =>
        Create(
            table,
            columns,
            keyColumns,
            versionColumn,
            tenantColumn,
            tenantProviderType,
            versionGenerated,
            mutable,
            rootColumnCount: columns.Length,
            discriminatorOrdinal: -1
        );

    /// <summary>
    /// Creates a validated shape for a flat entity (<paramref name="discriminatorOrdinal"/> = <c>-1</c>)
    /// or a table-per-hierarchy root entity (ADR-0034), whose columns are ordered root
    /// (<c>0..R-1</c>), discriminator (<c>R</c>), then subtype columns (<c>R+1..N-1</c>).
    /// </summary>
    /// <param name="table">The table, with its schema if it has one.</param>
    /// <param name="columns">Column names in hydrate ordinal order.</param>
    /// <param name="keyColumns">The key column names.</param>
    /// <param name="versionColumn">An optional version column.</param>
    /// <param name="tenantColumn">An optional tenant column, distinct from key and version.</param>
    /// <param name="tenantProviderType">Guid when a tenant column is supplied; null otherwise.</param>
    /// <param name="versionGenerated">Whether the database sets the version; it requires a version column.</param>
    /// <param name="mutable">Whether the session updates the entity.</param>
    /// <param name="rootColumnCount">Number of root columns (<c>ColumnCount</c> for flat shapes).</param>
    /// <param name="discriminatorOrdinal">Discriminator column ordinal (<c>-1</c> for flat shapes; <c>rootColumnCount</c> for TPH).</param>
    /// <returns>The immutable shape.</returns>
    public static EntityShape Create(
        TableName table,
        ReadOnlySpan<string> columns,
        ReadOnlySpan<string> keyColumns,
        string? versionColumn,
        string? tenantColumn,
        Type? tenantProviderType,
        bool versionGenerated,
        bool mutable,
        int rootColumnCount,
        int discriminatorOrdinal
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));

        if (columns.IsEmpty)
        {
            throw new ArgumentException(
                $"Table '{table}' must have at least one column.",
                nameof(columns)
            );
        }

        if (keyColumns.IsEmpty)
        {
            throw new ArgumentException(
                $"Table '{table}' must have at least one key column.",
                nameof(keyColumns)
            );
        }

        var columnCopy = columns.ToArray();

        for (var i = 0; i < columnCopy.Length; i++)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(columnCopy[i], nameof(columns));

            if (Array.IndexOf(columnCopy, columnCopy[i], 0, i) >= 0)
            {
                throw new ArgumentException(
                    $"Table '{table}' declares column '{columnCopy[i]}' more than once.",
                    nameof(columns)
                );
            }

            if (IndexIgnoringCase(columnCopy, columnCopy[i], i) is var other and >= 0)
            {
                throw new ArgumentException(
                    $"Table '{table}' declares columns '{columnCopy[other]}' and '{columnCopy[i]}', which differ only in letter case; query results are matched ignoring case (ADR-0006, Decision 8).",
                    nameof(columns)
                );
            }
        }

        var keyOrdinals = new int[keyColumns.Length];

        for (var i = 0; i < keyColumns.Length; i++)
        {
            var ordinal = Array.IndexOf(columnCopy, keyColumns[i]);

            if (ordinal < 0)
            {
                throw new ArgumentException(
                    $"Key column '{keyColumns[i]}' is not a column of table '{table}'.",
                    nameof(keyColumns)
                );
            }

            if (Array.IndexOf(keyOrdinals, ordinal, 0, i) >= 0)
            {
                throw new ArgumentException(
                    $"Table '{table}' declares key column '{keyColumns[i]}' more than once.",
                    nameof(keyColumns)
                );
            }

            keyOrdinals[i] = ordinal;
        }

        if (versionGenerated && versionColumn is null)
        {
            throw new ArgumentException(
                $"Table '{table}' has a generated version but no version column.",
                nameof(versionGenerated)
            );
        }

        var versionOrdinal = VersionOrdinalOf(table, columnCopy, keyOrdinals, versionColumn);

        var tenantOrdinal = TenantOrdinalOf(
            table,
            columnCopy,
            keyOrdinals,
            versionOrdinal,
            tenantColumn,
            tenantProviderType
        );

        ValidateHierarchy(
            table,
            columnCopy.Length,
            keyOrdinals,
            versionOrdinal,
            tenantOrdinal,
            rootColumnCount,
            discriminatorOrdinal
        );

        return new EntityShape(
            table,
            columnCopy,
            keyOrdinals,
            versionOrdinal,
            tenantOrdinal,
            tenantProviderType,
            versionGenerated,
            mutable,
            rootColumnCount,
            discriminatorOrdinal
        );
    }

    private static void ValidateHierarchy(
        TableName table,
        int columnCount,
        int[] keyOrdinals,
        int versionOrdinal,
        int tenantOrdinal,
        int rootColumnCount,
        int discriminatorOrdinal
    )
    {
        if (discriminatorOrdinal < -1)
        {
            throw new ArgumentException(
                $"Discriminator ordinal {discriminatorOrdinal} of table '{table}' must be -1 or a non-negative column ordinal.",
                nameof(discriminatorOrdinal)
            );
        }

        if (discriminatorOrdinal == -1)
        {
            if (rootColumnCount != columnCount)
            {
                throw new ArgumentException(
                    $"Flat table '{table}' must have rootColumnCount equal to column count ({columnCount}), got {rootColumnCount}.",
                    nameof(rootColumnCount)
                );
            }

            return;
        }

        if (rootColumnCount < 1 || rootColumnCount >= columnCount)
        {
            throw new ArgumentException(
                $"TPH table '{table}' must have at least one root column and room for the discriminator column (column count {columnCount}), got rootColumnCount {rootColumnCount}.",
                nameof(rootColumnCount)
            );
        }

        if (discriminatorOrdinal != rootColumnCount)
        {
            throw new ArgumentException(
                $"TPH table '{table}' must place its discriminator at ordinal {rootColumnCount} (right after root columns), got {discriminatorOrdinal}.",
                nameof(discriminatorOrdinal)
            );
        }

        foreach (var keyOrdinal in keyOrdinals)
        {
            if (keyOrdinal >= rootColumnCount)
            {
                throw new ArgumentException(
                    $"Key column ordinal {keyOrdinal} of TPH table '{table}' must be within root columns (0..{rootColumnCount - 1}).",
                    nameof(keyOrdinals)
                );
            }
        }

        if (versionOrdinal >= rootColumnCount)
        {
            throw new ArgumentException(
                $"Version column ordinal {versionOrdinal} of TPH table '{table}' must be within root columns (0..{rootColumnCount - 1}).",
                nameof(versionOrdinal)
            );
        }

        if (tenantOrdinal >= rootColumnCount)
        {
            throw new ArgumentException(
                $"Tenant column ordinal {tenantOrdinal} of TPH table '{table}' must be within root columns (0..{rootColumnCount - 1}).",
                nameof(tenantOrdinal)
            );
        }
    }

    private static int TenantOrdinalOf(
        TableName table,
        string[] columns,
        int[] keyOrdinals,
        int versionOrdinal,
        string? tenantColumn,
        Type? tenantProviderType
    )
    {
        if (tenantColumn is null)
        {
            if (tenantProviderType is not null)
            {
                throw new ArgumentException(
                    "A tenant provider type requires a tenant column.",
                    nameof(tenantProviderType)
                );
            }

            return -1;
        }

        var ordinal = Array.IndexOf(columns, tenantColumn);

        if (ordinal < 0 || Array.IndexOf(keyOrdinals, ordinal) >= 0 || ordinal == versionOrdinal)
        {
            throw new ArgumentException(
                $"Tenant column '{tenantColumn}' of table '{table}' must be a column distinct from key and version.",
                nameof(tenantColumn)
            );
        }

        if (tenantProviderType != typeof(Guid))
        {
            throw new ArgumentException(
                "The canonical tenant provider type must be Guid.",
                nameof(tenantProviderType)
            );
        }

        return ordinal;
    }

    private static int VersionOrdinalOf(
        TableName table,
        string[] columns,
        int[] keyOrdinals,
        string? versionColumn
    )
    {
        if (versionColumn is null)
        {
            return -1;
        }

        var ordinal = Array.IndexOf(columns, versionColumn);

        if (ordinal < 0)
        {
            throw new ArgumentException(
                $"Version column '{versionColumn}' is not a column of table '{table}'.",
                nameof(versionColumn)
            );
        }

        if (Array.IndexOf(keyOrdinals, ordinal) >= 0)
        {
            throw new ArgumentException(
                $"Version column '{versionColumn}' of table '{table}' is a key column.",
                nameof(versionColumn)
            );
        }

        return ordinal;
    }

    /// <summary>Finds a column before <paramref name="end"/> equal to <paramref name="name"/> ignoring case, or -1.</summary>
    private static int IndexIgnoringCase(string[] columns, string name, int end)
    {
        for (var index = 0; index < end; index++)
        {
            if (string.Equals(columns[index], name, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }

        return -1;
    }

    private static KeyColumns KeyColumnsOf(string[] columns, int[] keyOrdinals)
    {
        var names = new string[keyOrdinals.Length];

        for (var i = 0; i < names.Length; i++)
        {
            names[i] = columns[keyOrdinals[i]];
        }

        return KeyColumns.Of(names);
    }
}
