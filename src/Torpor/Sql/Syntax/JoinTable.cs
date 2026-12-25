using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Torpor.Sql.Syntax;

/// <summary>
/// Metadata and SQL statement builders for a many-to-many join table (ADR-0035, Decision 4):
/// owner and target foreign keys, shared composite key column mapping, optional tenant
/// discriminator column under <c>TenantIsolation.Column</c>, synthetic batch grouping aliases,
/// and composite owner key casts.
/// </summary>
internal sealed partial class JoinTable
{
    private const string TargetAlias = "t";
    private const string JoinAlias = "j";
    private const string GroupAliasPrefix = "__torpor_owner_";

    private readonly EntityShape _targetShape;
    private readonly IRowRestriction? _targetFilter;
    private readonly int[] _sharedOwnerIndexForTarget;
    private readonly DatabaseTypeName?[]? _ownerKeyValueTypes;
    private readonly ReadOnlyCollection<string> _groupColumns;
    private readonly ColumnDefinition[]? _pairDefinitions;

    public JoinTable(
        TableName table,
        EntityShape ownerShape,
        EntityShape targetShape,
        KeyColumns ownerKey,
        KeyColumns targetKey,
        string? joinTenantColumn = null,
        IReadOnlyList<ColumnDefinition>? ownerDefinitions = null,
        IReadOnlyList<ColumnDefinition>? targetDefinitions = null,
        IRowRestriction? targetFilter = null
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentNullException.ThrowIfNull(ownerShape);
        ArgumentNullException.ThrowIfNull(targetShape);
        ArgumentNullException.ThrowIfNull(ownerKey);
        ArgumentNullException.ThrowIfNull(targetKey);

        ValidateKeyShape(table, ownerShape, ownerKey, "owner", nameof(ownerKey));
        ValidateKeyShape(table, targetShape, targetKey, "target", nameof(targetKey));

        var ownerByIgnoreCase = IndexKeyColumns(table, ownerKey, "owner", nameof(ownerKey));

        _ = IndexKeyColumns(table, targetKey, "target", nameof(targetKey));

        var copiedOwnerDefs = CopyDefinitions(
            ownerShape,
            ownerDefinitions,
            nameof(ownerDefinitions)
        );

        var copiedTargetDefs = CopyDefinitions(
            targetShape,
            targetDefinitions,
            nameof(targetDefinitions)
        );

        var sharedOwnerIndexForTarget = MatchSharedColumns(
            table,
            ownerShape,
            targetShape,
            ownerKey,
            targetKey,
            ownerByIgnoreCase,
            copiedOwnerDefs,
            copiedTargetDefs
        );

        var resolvedTenant = ResolveTenantColumn(
            table,
            ownerShape,
            targetShape,
            ownerByIgnoreCase,
            targetKey,
            joinTenantColumn
        );

        Table = table;
        _targetShape = targetShape;
        _targetFilter = targetFilter;
        OwnerKey = ownerKey;
        TargetKey = targetKey;
        JoinTenantColumn = resolvedTenant;
        _sharedOwnerIndexForTarget = sharedOwnerIndexForTarget;

        _pairDefinitions = PairDefinitions(
            ownerShape,
            targetShape,
            copiedOwnerDefs,
            copiedTargetDefs,
            sharedOwnerIndexForTarget
        );

        _ownerKeyValueTypes = EntityStatementSyntax.KeyValueTypes(ownerShape, copiedOwnerDefs);
        _groupColumns = Array.AsReadOnly(BuildGroupColumns(targetShape, ownerKey.Count));
        HasSharedColumns = Array.Exists(sharedOwnerIndexForTarget, static index => index >= 0);
    }

    public TableName Table { get; }

    public TableName TargetTable => _targetShape.Table;

    public KeyColumns OwnerKey { get; }

    public KeyColumns TargetKey { get; }

    public string? JoinTenantColumn { get; }

    /// <summary>
    /// Maps each target key column index to the matching owner key column index when shared, or
    /// <c>-1</c> when the target key column is distinct.
    /// </summary>
    public ReadOnlySpan<int> SharedOwnerIndices => _sharedOwnerIndexForTarget;

    public bool HasSharedColumns { get; }

    /// <summary>Gets the synthetic output column aliases for multi-owner batch/fetch grouping.</summary>
    public IReadOnlyList<string> GroupColumns => _groupColumns;

    /// <summary>Gets per-leaf database type casts for composite owner keys, or empty when none apply.</summary>
    public ReadOnlySpan<DatabaseTypeName?> OwnerKeyValueTypes => _ownerKeyValueTypes;

    /// <summary>
    /// Builds <c>SELECT t."c0", ... FROM &lt;target&gt; AS t INNER JOIN &lt;join&gt; AS j ON ... WHERE j.&lt;owner_fk&gt; = $1 [AND j.&lt;join_tenant&gt; = $t] [AND t.&lt;target_tenant&gt; = $t]</c>.
    /// </summary>
    public JoinSelectStatement SelectByOwner()
    {
        var columns = TargetColumns(extraCount: 0);
        var where = Restricted(KeyPredicate.EqualQualified(JoinAlias, OwnerKey, 0));

        return JoinSelectStatement.From(TargetTableAlias(), columns, [JoinClause()], where);
    }

    /// <summary>
    /// Builds the multi-owner joined <c>SELECT</c> projecting explicit target columns strictly
    /// before aliased join owner-key columns (<see cref="GroupColumns"/>), using <c>= ANY($1)</c>
    /// for single-column keys and cast <c>unnest</c> predicates for composite keys.
    /// </summary>
    public JoinSelectStatement SelectByOwnersIn()
    {
        var columns = TargetColumns(extraCount: OwnerKey.Count);
        var targetCount = _targetShape.ColumnCount;

        for (var i = 0; i < OwnerKey.Count; i++)
        {
            columns[targetCount + i] = AliasedColumn.Of(
                QualifiedColumnReference.Of(JoinAlias, OwnerKey[i]),
                _groupColumns[i]
            );
        }

        var where = Restricted(
            KeyPredicate.InQualified(JoinAlias, OwnerKey, 0, _ownerKeyValueTypes)
        );

        return JoinSelectStatement.From(TargetTableAlias(), columns, [JoinClause()], where);
    }

    /// <summary>
    /// Builds <c>DELETE FROM &lt;join&gt; WHERE &lt;owner_fk&gt; = $1 [AND &lt;join_tenant&gt; = $t]</c>.
    /// </summary>
    public DeleteStatement DeleteByOwner()
    {
        var predicate = KeyPredicate.Equal(OwnerKey, 0);

        var where = JoinTenantColumn is { } tenant
            ? Conjunction.Of([
                predicate,
                Equality.Of(ColumnReference.Named(tenant), ParameterReference.At(OwnerKey.Count)),
            ])
            : predicate;

        return DeleteStatement.From(Table, where);
    }

    /// <summary>
    /// Builds <c>DELETE FROM &lt;join&gt; WHERE ...</c> deduplicating shared composite key columns
    /// and appending the optional join tenant column.
    /// </summary>
    public DeleteStatement DeletePair()
    {
        var columns = PairColumns();
        var terms = new SqlExpression[columns.Length];

        for (var i = 0; i < columns.Length; i++)
        {
            terms[i] = Equality.Of(columns[i], ParameterReference.At(i));
        }

        return DeleteStatement.From(Table, Conjunction.Of(terms));
    }

    /// <summary>
    /// Builds <c>INSERT INTO &lt;join&gt; (...) VALUES (...)</c> writing shared composite key
    /// columns once and appending the optional join tenant column.
    /// </summary>
    public InsertStatement Insert()
    {
        var columns = PairColumns();
        var values = new SqlExpression[columns.Length];

        for (var i = 0; i < columns.Length; i++)
        {
            values[i] = ParameterReference.At(i);
        }

        return InsertStatement.Into(Table, columns, values);
    }

    private TableAlias TargetTableAlias() => TableAlias.Of(_targetShape.Table, TargetAlias);

    private InnerJoinClause JoinClause()
    {
        var targetKeyOrdinals = _targetShape.KeyOrdinals;

        if (TargetKey.Count == 1)
        {
            return InnerJoinClause.Of(
                TableAlias.Of(Table, JoinAlias),
                JoinEquality(0, targetKeyOrdinals[0])
            );
        }

        var terms = new SqlExpression[TargetKey.Count];

        for (var i = 0; i < TargetKey.Count; i++)
        {
            terms[i] = JoinEquality(i, targetKeyOrdinals[i]);
        }

        return InnerJoinClause.Of(TableAlias.Of(Table, JoinAlias), Conjunction.Of(terms));
    }

    private Equality JoinEquality(int targetKeyIndex, int targetOrdinal) =>
        Equality.Of(
            QualifiedColumnReference.Of(JoinAlias, TargetKey[targetKeyIndex]),
            QualifiedColumnReference.Of(TargetAlias, _targetShape.ColumnAt(targetOrdinal))
        );

    private SqlExpression[] TargetColumns(int extraCount)
    {
        var count = _targetShape.ColumnCount;
        var columns = new SqlExpression[count + extraCount];

        for (var i = 0; i < count; i++)
        {
            columns[i] = QualifiedColumnReference.Of(TargetAlias, _targetShape.ColumnAt(i));
        }

        return columns;
    }

    // The parameters are the owner key, the discriminator values of a subtype target, then the
    // tenant (ADR-0034, §4.2).
    private SqlExpression Restricted(SqlExpression ownerKey)
    {
        if (_targetFilter is not { } filter)
        {
            return WithJoinAndTargetTenant(ownerKey, OwnerKey.Count);
        }

        var discriminator = QualifiedColumnReference.Of(
            TargetAlias,
            _targetShape.ColumnAt(_targetShape.DiscriminatorOrdinal)
        );

        return WithJoinAndTargetTenant(
            Conjunction.Of([ownerKey, filter.Predicate(discriminator, OwnerKey.Count)]),
            OwnerKey.Count + filter.ParameterCount
        );
    }

    private SqlExpression WithJoinAndTargetTenant(SqlExpression predicate, int nextParameter)
    {
        if (JoinTenantColumn is not { } joinTenant)
        {
            return predicate;
        }

        var joinPredicate = Equality.Of(
            QualifiedColumnReference.Of(JoinAlias, joinTenant),
            ParameterReference.At(nextParameter)
        );

        if (!_targetShape.IsTenantScoped)
        {
            return Conjunction.Of([predicate, joinPredicate]);
        }

        var targetPredicate = Equality.Of(
            QualifiedColumnReference.Of(
                TargetAlias,
                _targetShape.ColumnAt(_targetShape.TenantOrdinal)
            ),
            ParameterReference.At(nextParameter)
        );

        return Conjunction.Of([predicate, joinPredicate, targetPredicate]);
    }

    private ColumnReference[] PairColumns()
    {
        var unsharedTargetCount = 0;

        for (var i = 0; i < _sharedOwnerIndexForTarget.Length; i++)
        {
            if (_sharedOwnerIndexForTarget[i] < 0)
            {
                unsharedTargetCount++;
            }
        }

        var tenantCount = JoinTenantColumn is null ? 0 : 1;
        var columns = new ColumnReference[OwnerKey.Count + unsharedTargetCount + tenantCount];
        var position = 0;

        for (var i = 0; i < OwnerKey.Count; i++)
        {
            columns[position++] = ColumnReference.Named(OwnerKey[i]);
        }

        for (var i = 0; i < TargetKey.Count; i++)
        {
            if (_sharedOwnerIndexForTarget[i] < 0)
            {
                columns[position++] = ColumnReference.Named(TargetKey[i]);
            }
        }

        if (JoinTenantColumn is { } tenant)
        {
            columns[position] = ColumnReference.Named(tenant);
        }

        return columns;
    }

    private static void ValidateKeyShape(
        TableName table,
        EntityShape shape,
        KeyColumns key,
        string side,
        string parameterName
    )
    {
        if (!key.IsComplete())
        {
            throw new ArgumentException(
                $"Join table '{table}' {side} key must name non-empty columns.",
                parameterName
            );
        }

        if (key.Count != shape.KeyOrdinals.Length)
        {
            throw new ArgumentException(
                $"Join table '{table}' {side} key has {key.Count} column(s), but '{shape.Table}' has {shape.KeyOrdinals.Length} key leaf(ves).",
                parameterName
            );
        }
    }

    private static Dictionary<string, int> IndexKeyColumns(
        TableName table,
        KeyColumns key,
        string side,
        string parameterName
    )
    {
        var indexByIgnoreCase = new Dictionary<string, int>(
            key.Count,
            StringComparer.OrdinalIgnoreCase
        );

        for (var i = 0; i < key.Count; i++)
        {
            if (!indexByIgnoreCase.TryAdd(key[i], i))
            {
                throw new ArgumentException(
                    $"Join table '{table}' repeats {side} foreign key column '{key[i]}'.",
                    parameterName
                );
            }
        }

        return indexByIgnoreCase;
    }

    private static ColumnDefinition[]? CopyDefinitions(
        EntityShape shape,
        IReadOnlyList<ColumnDefinition>? definitions,
        string parameterName
    )
    {
        if (definitions is null)
        {
            return null;
        }

        if (definitions.Count != shape.ColumnCount)
        {
            throw new ArgumentException(
                $"Column definitions for '{shape.Table}' must describe all {shape.ColumnCount} columns (received {definitions.Count}).",
                parameterName
            );
        }

        var copied = new ColumnDefinition[definitions.Count];

        for (var i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i]
                ?? throw new ArgumentException(
                    $"Column definition at index {i} for '{shape.Table}' cannot be null.",
                    parameterName
                );

            var expectedName = shape.ColumnAt(i);

            if (!string.Equals(definition.Name, expectedName, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Column definition at index {i} for '{shape.Table}' names '{definition.Name}', expected '{expectedName}'.",
                    parameterName
                );
            }

            copied[i] = definition;
        }

        return copied;
    }

    private static int[] MatchSharedColumns(
        TableName table,
        EntityShape ownerShape,
        EntityShape targetShape,
        KeyColumns ownerKey,
        KeyColumns targetKey,
        Dictionary<string, int> ownerByIgnoreCase,
        ColumnDefinition[]? ownerDefinitions,
        ColumnDefinition[]? targetDefinitions
    )
    {
        var mapping = new int[targetKey.Count];
        Array.Fill(mapping, -1);

        var sharedCount = 0;

        for (var targetIndex = 0; targetIndex < targetKey.Count; targetIndex++)
        {
            var targetColumn = targetKey[targetIndex];

            if (!ownerByIgnoreCase.TryGetValue(targetColumn, out var ownerIndex))
            {
                continue;
            }

            var ownerColumn = ownerKey[ownerIndex];

            if (!string.Equals(ownerColumn, targetColumn, StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Join table '{table}' has a case-only column collision between '{ownerColumn}' and '{targetColumn}'.",
                    nameof(targetKey)
                );
            }

            if ((ownerDefinitions is null) != (targetDefinitions is null))
            {
                throw new ArgumentException(
                    $"Shared join column '{targetColumn}' on table '{table}' requires both ownerDefinitions and targetDefinitions to verify type compatibility.",
                    ownerDefinitions is null ? nameof(ownerDefinitions) : nameof(targetDefinitions)
                );
            }

            if (ownerDefinitions is not null && targetDefinitions is not null)
            {
                var ownerDef = ownerDefinitions[ownerShape.KeyOrdinals[ownerIndex]];
                var targetDef = targetDefinitions[targetShape.KeyOrdinals[targetIndex]];

                if (
                    ownerDef.ProviderType != targetDef.ProviderType
                    || ownerDef.DatabaseType != targetDef.DatabaseType
                )
                {
                    throw new ArgumentException(
                        $"Shared join column '{targetColumn}' on table '{table}' has incompatible types between '{ownerShape.Table}' ({FormatDefinition(ownerDef)}) and '{targetShape.Table}' ({FormatDefinition(targetDef)}).",
                        nameof(targetKey)
                    );
                }
            }

            mapping[targetIndex] = ownerIndex;
            sharedCount++;
        }

        if (sharedCount == ownerKey.Count || sharedCount == targetKey.Count)
        {
            throw new ArgumentException(
                $"Join table '{table}' must keep at least one distinct foreign key column per side.",
                nameof(targetKey)
            );
        }

        return mapping;
    }

    private static string? ResolveTenantColumn(
        TableName table,
        EntityShape ownerShape,
        EntityShape targetShape,
        Dictionary<string, int> ownerByIgnoreCase,
        KeyColumns targetKey,
        string? joinTenantColumn
    )
    {
        if (!ownerShape.IsTenantScoped)
        {
            if (targetShape.IsTenantScoped)
            {
                throw new ArgumentException(
                    $"Join table '{table}' cannot link global owner '{ownerShape.Table}' to tenant-scoped target '{targetShape.Table}'.",
                    nameof(targetShape)
                );
            }

            if (joinTenantColumn is not null)
            {
                throw new ArgumentException(
                    $"Join table '{table}' cannot declare a tenant column when both '{ownerShape.Table}' and '{targetShape.Table}' are global.",
                    nameof(joinTenantColumn)
                );
            }

            return null;
        }

        if (joinTenantColumn is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(joinTenantColumn);
        }

        var resolved = joinTenantColumn ?? ownerShape.ColumnAt(ownerShape.TenantOrdinal);

        if (ownerByIgnoreCase.ContainsKey(resolved))
        {
            throw new ArgumentException(
                $"Join table '{table}' tenant column '{resolved}' collides with an owner foreign key column.",
                nameof(joinTenantColumn)
            );
        }

        for (var i = 0; i < targetKey.Count; i++)
        {
            if (string.Equals(targetKey[i], resolved, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"Join table '{table}' tenant column '{resolved}' collides with a target foreign key column.",
                    nameof(joinTenantColumn)
                );
            }
        }

        return resolved;
    }

    private static string[] BuildGroupColumns(EntityShape targetShape, int ownerKeyCount)
    {
        var used = new HashSet<string>(
            targetShape.ColumnCount + ownerKeyCount,
            StringComparer.OrdinalIgnoreCase
        );

        for (var i = 0; i < targetShape.ColumnCount; i++)
        {
            used.Add(targetShape.ColumnAt(i));
        }

        var aliases = new string[ownerKeyCount];

        for (var i = 0; i < ownerKeyCount; i++)
        {
            var baseAlias = $"{GroupAliasPrefix}{i}";
            var candidate = baseAlias;
            var suffix = 1;

            while (!used.Add(candidate))
            {
                candidate = $"{baseAlias}_{suffix}";
                suffix++;
            }

            aliases[i] = candidate;
        }

        return aliases;
    }

    private static string FormatDefinition(ColumnDefinition definition) =>
        definition.DatabaseType is { } databaseType
            ? $"{definition} [databaseType={databaseType}]"
            : definition.ToString();
}
