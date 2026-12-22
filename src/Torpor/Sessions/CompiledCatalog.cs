using System;
using System.Collections.Generic;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sessions.Schema;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The frozen, internal form of a <see cref="MappingCatalog"/>: one compiled entry per entity slot,
/// verified and with its SQL rendered, and the factory's <see cref="ValueConversions"/>. It is built
/// from a copy of the registrations, so the builder can change afterwards without reaching it.
/// Thread-safe, because it never changes.
/// </summary>
internal sealed class CompiledCatalog
{
    private readonly CompiledEntity?[] _entities;

    private CompiledCatalog(
        CompiledEntity?[] entities,
        ValueConversions conversions,
        MappedNames mappedNames,
        IReadOnlyList<EnumColumnDefinition> enumColumns
    )
    {
        _entities = entities;
        Conversions = conversions;
        MappedNames = mappedNames;
        EnumColumns = enumColumns;

        foreach (var entity in entities)
        {
            if (entity?.Model.Shape.IsTenantScoped == true)
            {
                HasTenantMappings = true;

                break;
            }
        }
    }

    /// <summary>Gets the number of entity slots a session must hold.</summary>
    public int SlotCount => _entities.Length;

    public bool HasTenantMappings { get; }

    /// <summary>Gets the enum columns of the factory's mappings, for the DDL that constrains them.</summary>
    public IReadOnlyList<EnumColumnDefinition> EnumColumns { get; }

    /// <summary>Gets the value conversions of the factory: parameters, scalars and projection members.</summary>
    public ValueConversions Conversions { get; }

    /// <summary>Gets the quoted names of the factory's entities, which the mapped-name holes of native queries are written from (ADR-0023, Decision 7).</summary>
    public MappedNames MappedNames { get; }

    /// <summary>
    /// Gets the column maps of the projections this factory's sessions ran (ADR-0006, Decision 8):
    /// per factory, because two factories may match the same statement text to different headers.
    /// </summary>
    public ProjectionColumnMaps ProjectionColumnMaps { get; } = new();

    /// <summary>
    /// Compares every mapped table, column and enum column with a database's catalog (ADR-0029)
    /// and returns every mismatch.
    /// </summary>
    /// <param name="schema">The catalog.</param>
    /// <param name="reader">The reader that read it, which judges column types.</param>
    /// <returns>Every mismatch, ordered by table and column; empty when the database matches.</returns>
    public IReadOnlyList<SchemaMismatch> CompareSchema(
        DatabaseSchema schema,
        ISchemaReader reader
    ) => SchemaComparer.Compare(ExpectedTables(), EnumColumns, schema, reader);

    /// <summary>The script that creates what the mappings need (ADR-0040). Built on each call.</summary>
    /// <param name="dialect">The dialect that writes it.</param>
    /// <returns>The script.</returns>
    /// <exception cref="InvalidOperationException">The script cannot be written (Decision 6).</exception>
    public SchemaCreationScript CreationScript(ISqlDialect dialect) =>
        SchemaCreationPlan.Write(dialect, ExpectedTables(), EnumColumns, NamedSchemas());

    /// <summary>
    /// The schemas the mappings name explicitly: of a qualified table, and of a qualified native
    /// enum type. The search path's schemas are the reader's to add (ADR-0029, Decision 6).
    /// </summary>
    public IReadOnlyCollection<string> NamedSchemas()
    {
        var schemas = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var entity in _entities)
        {
            if (entity?.Model is not { } model || model is SubclassModel)
            {
                continue;
            }

            if (model.Shape.Table.Schema is { } schema)
            {
                schemas.Add(schema);
            }

            foreach (var elementTable in entity.Statements.ElementTables)
            {
                if (elementTable.Table.Schema is { } elementSchema)
                {
                    schemas.Add(elementSchema);
                }
            }
        }

        foreach (var column in EnumColumns)
        {
            if (column.Table.Schema is { } schema)
            {
                schemas.Add(schema);
            }

            if (column is NativeEnumColumn { Type.Schema: { } typeSchema })
            {
                schemas.Add(typeSchema);
            }
        }

        return schemas;
    }

    /// <summary>
    /// Every table the mappings use, with each column they read or write: the shape's columns
    /// with their definitions, the owner key a key-owning collection adds to its child's table, and
    /// the keys and indexes of <see cref="ImpliedKeysAndIndexes"/>. Built on each call, never with the factory.
    /// </summary>
    internal List<ExpectedTable> ExpectedTables()
    {
        var tables = new Dictionary<TableName, ExpectedTable>();
        var ordered = new List<ExpectedTable>();

        ExpectedTable TableOf(EntityModel model)
        {
            if (!tables.TryGetValue(model.Shape.Table, out var table))
            {
                tables[model.Shape.Table] = table = new ExpectedTable(
                    model.Shape.Table,
                    model.EntityName
                );

                ordered.Add(table);
            }

            return table;
        }

        foreach (var entity in _entities)
        {
            if (entity?.Model is not { } model || model is SubclassModel)
            {
                continue;
            }

            var table = TableOf(model);

            if (model.Shape.DiscriminatorOrdinal >= 0)
            {
                table.StoreHierarchy(model.EntityName);
            }

            var definitions = model.ColumnDefinitions;

            for (var ordinal = 0; ordinal < model.Shape.ColumnCount; ordinal++)
            {
                var definition = ExpectedDefinitionFor(model, ordinal, definitions);

                table.Add(
                    model.EntityName,
                    new ExpectedColumn(
                        model.Shape.ColumnAt(ordinal),
                        definition,
                        ComparesNullability: true,
                        IsGenerated: model.Shape.IsVersionGenerated
                            && ordinal == model.Shape.VersionOrdinal
                    ),
                    ColumnOrigin.Mapped
                );
            }
        }

        foreach (var entity in _entities)
        {
            if (entity?.Model is not { } owner || owner is SubclassModel)
            {
                continue;
            }

            foreach (var edge in owner.Associations.OneToMany)
            {
                if (edge.OwnsKey && ModelOf(edge.Child) is { } child)
                {
                    // The owner key holds the owner's key: its columns pair with the owner's key
                    // columns by position (ADR-0026). A column the child maps itself (a shared key
                    // leaf) is expected already, with the child's own definition, so Add keeps it.
                    var keyOrdinals = owner.Shape.KeyOrdinals;

                    // CollectionEdges.Of refused any other count when the catalog was compiled.
                    if (edge.ForeignKey.Count != keyOrdinals.Length)
                    {
                        throw new InvalidOperationException(
                            $"Invariant: the key-owning collection '{edge.Collection}' of '{owner.EntityName}' names {edge.ForeignKey.Count} key column(s) for a key of {keyOrdinals.Length}."
                        );
                    }

                    var described = owner.ColumnDefinitions.Count > 0;

                    for (var position = 0; position < edge.ForeignKey.Count; position++)
                    {
                        var column = edge.ForeignKey[position];
                        var key = described ? owner.ColumnDefinitions[keyOrdinals[position]] : null;

                        TableOf(child)
                            .Add(
                                owner.EntityName,
                                new ExpectedColumn(
                                    column,
                                    key?.For(column, isNullable: false),
                                    ComparesNullability: false
                                ),
                                ColumnOrigin.OwnerKey
                            );
                    }
                }
            }

            var elementTables = entity.Statements.ElementTables;

            for (var index = 0; index < elementTables.Length; index++)
            {
                var elementTable = elementTables[index];
                var edge = owner.Associations.ElementCollections[index];
                var keyOrdinals = owner.Shape.KeyOrdinals;
                var described = owner.ColumnDefinitions.Count > 0;
                var expected = new ExpectedTable(
                    elementTable.Table,
                    $"{owner.EntityName}.{edge.Collection}"
                );

                for (var position = 0; position < elementTable.ForeignKey.Count; position++)
                {
                    var column = elementTable.ForeignKey[position];
                    var key = described ? owner.ColumnDefinitions[keyOrdinals[position]] : null;

                    expected.Add(
                        expected.Entity,
                        new ExpectedColumn(
                            column,
                            key?.For(column, isNullable: false),
                            ComparesNullability: true
                        ),
                        ColumnOrigin.Element
                    );
                }

                if (elementTable.TenantColumn is { } tenantColumn)
                {
                    var tenantDef = described
                        ? owner.ColumnDefinitions[owner.Shape.TenantOrdinal]
                        : null;

                    expected.Add(
                        expected.Entity,
                        new ExpectedColumn(
                            tenantColumn,
                            tenantDef?.For(tenantColumn, isNullable: false),
                            ComparesNullability: true
                        ),
                        ColumnOrigin.Element
                    );
                }

                foreach (var column in elementTable.ElementColumns)
                {
                    expected.Add(
                        expected.Entity,
                        new ExpectedColumn(column.Name, column, ComparesNullability: true),
                        ColumnOrigin.Element
                    );
                }

                tables[elementTable.Table] = expected;
                ordered.Add(expected);
            }
        }

        ImpliedKeysAndIndexes.AddTo(tables, _entities);

        return ordered;
    }

    private EntityModel? ModelOf(Type entityType)
    {
        foreach (var entity in _entities)
        {
            if (entity?.Model.EntityType == entityType)
            {
                return entity.Model;
            }
        }

        return null;
    }

    /// <summary>Gets the subclass model at <paramref name="slot"/> when that slot holds a TPH subclass.</summary>
    public bool TryGetSubclass(int slot, out SubclassModel subclass)
    {
        if ((uint)slot < (uint)_entities.Length && _entities[slot]?.Model is SubclassModel found)
        {
            subclass = found;

            return true;
        }

        subclass = null!;

        return false;
    }

    /// <summary>Creates the root tracker stored at <paramref name="rootSlot"/>.</summary>
    public EntityTracker CreateRootTracker(int rootSlot, ILoaderSession session)
    {
        var entity = _entities[rootSlot]!;

        return entity.Model.CreateTracker(entity.Statements, entity.FlushRank, session);
    }

    /// <summary>Creates the tracker of an entity, checking its identifier type.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered, or is identified by another type.</exception>
    public EntityTracker<TEntity, TId> CreateTracker<TEntity, TId>(ILoaderSession session)
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var entity = EntityAt<TEntity>();

        return entity.Model is EntityModel<TEntity, TId> model
            ? model.CreateTracker(entity.Statements, entity.FlushRank, session)
            : throw entity.Model.WrongIdentifier(typeof(TId));
    }

    /// <summary>Creates the tracker of an entity whose identifier type the caller does not know.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered.</exception>
    public EntityTracker<TEntity> CreateTracker<TEntity>(ILoaderSession session)
        where TEntity : class
    {
        var entity = EntityAt<TEntity>();

        // The slot of TEntity only ever holds a model of TEntity, so this cast cannot fail.
        return (EntityTracker<TEntity>)
            entity.Model.CreateTracker(entity.Statements, entity.FlushRank, session);
    }

    /// <summary>Creates the write source of an entity for a stateless session (ADR-0033, Decision 1).</summary>
    /// <param name="tenant">The tenant of the session, if any.</param>
    /// <exception cref="InvalidOperationException">
    /// The entity is not registered, or is tenant-scoped and the session has no tenant.
    /// </exception>
    public StatelessWrites<TEntity> CreateStatelessWrites<TEntity>(TenantIdentifier? tenant)
        where TEntity : class
    {
        var entity = EntityAt<TEntity>();

        // The slot of TEntity only ever holds a model of TEntity, so this cast cannot fail.
        return (StatelessWrites<TEntity>)
            entity.Model.CreateStatelessWrites(entity.Statements, tenant);
    }

    /// <summary>Creates the untracked reader of an entity for a stateless session, checking its identifier type (ADR-0033, Decision 5).</summary>
    /// <param name="tenant">The tenant of the session, if any.</param>
    /// <exception cref="InvalidOperationException">
    /// The entity is not registered, is identified by another type, or is tenant-scoped and the
    /// session has no tenant.
    /// </exception>
    public UntrackedEntities<TEntity, TId> CreateUntrackedEntities<TEntity, TId>(
        TenantIdentifier? tenant
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
    {
        var entity = EntityAt<TEntity>();

        return entity.Model is EntityModel<TEntity, TId> model
            ? model.CreateUntrackedEntities(entity.Statements, tenant)
            : throw entity.Model.WrongIdentifier(typeof(TId));
    }

    /// <summary>Creates the untracked reader of an entity whose identifier type the caller does not know (ADR-0033, Decision 5).</summary>
    /// <param name="tenant">The tenant of the session, if any.</param>
    /// <exception cref="InvalidOperationException">
    /// The entity is not registered, or is tenant-scoped and the session has no tenant.
    /// </exception>
    public UntrackedEntities<TEntity> CreateUntrackedEntities<TEntity>(TenantIdentifier? tenant)
        where TEntity : class
    {
        var entity = EntityAt<TEntity>();

        // The slot of TEntity only ever holds a model of TEntity, so this cast cannot fail.
        return (UntrackedEntities<TEntity>)
            entity.Model.CreateUntrackedEntities(entity.Statements, tenant);
    }

    /// <summary>Creates the write source of the entity at a slot, such as the root of a hierarchy.</summary>
    public StatelessWrites CreateStatelessWritesAt(int slot, TenantIdentifier? tenant)
    {
        var entity = _entities[slot]!;

        return entity.Model.CreateStatelessWrites(entity.Statements, tenant);
    }

    /// <summary>Creates the untracked reader of the entity at a slot, such as the root of a hierarchy.</summary>
    public UntrackedEntities CreateUntrackedEntitiesAt(int slot, TenantIdentifier? tenant)
    {
        var entity = _entities[slot]!;

        return entity.Model.CreateUntrackedEntities(entity.Statements, tenant);
    }

    /// <summary>Gets the column maps of an entity's query results.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered.</exception>
    public EntityColumnMapCache ColumnMapsOf<TEntity>()
        where TEntity : class => EntityAt<TEntity>().ColumnMaps;

    public EntityShape ShapeOf<TEntity>()
        where TEntity : class => EntityAt<TEntity>().Model.Shape;

    /// <summary>Gets what the criteria queries of an entity read.</summary>
    /// <exception cref="InvalidOperationException">The entity is not registered.</exception>
    public CriteriaSource CriteriaSourceOf<TEntity>()
        where TEntity : class => EntityAt<TEntity>().CriteriaSource;

    /// <summary>Queries tenant membership through the compiled mapping, without creating a tracker.</summary>
    /// <remarks>
    /// <c>CollectionEdges.Of</c> refuses unregistered children while compiling the factory, so the
    /// inspection of a mapped collection cannot reach <c>EntityAt</c> with an unregistered child type.
    /// </remarks>
    public bool HasValidMembership<TEntity>(TEntity entity, ILoaderSession session)
        where TEntity : class =>
        EntityAt<TEntity>().Model.HasValidMembership(entity, session.TenantIdentifier);

    /// <summary>Creates the error for a caller that named another identifier type for a registered entity.</summary>
    /// <returns>The exception, naming both identifier types.</returns>
    public InvalidOperationException WrongIdentifier<TEntity, TId>()
        where TEntity : class => EntityAt<TEntity>().Model.WrongIdentifier(typeof(TId));

    private CompiledEntity EntityAt<TEntity>()
        where TEntity : class
    {
        var index = EntitySlot<TEntity>.Index;

        return index < _entities.Length && _entities[index] is { } entity
            ? entity
            : throw NotRegistered<TEntity>();
    }

    private static void VerifyAll(ReadOnlySpan<EntityModel?> models)
    {
        var failures = new List<MappingMismatchException>();

        foreach (var model in models)
        {
            try
            {
                model?.Verify();
            }
            catch (MappingMismatchException failure)
            {
                failures.Add(failure);
            }
        }

        if (failures.Count > 0)
        {
            throw new AggregateException("Torpor mappings do not match their entities.", failures);
        }
    }

    private static ColumnDefinition? ExpectedDefinitionFor(
        EntityModel model,
        int ordinal,
        IReadOnlyList<ColumnDefinition> definitions
    )
    {
        if (definitions.Count == 0)
        {
            return null;
        }

        var definition = definitions[ordinal];

        if (model.Shape.DiscriminatorOrdinal < 0)
        {
            return definition;
        }

        return (ordinal - model.Shape.DiscriminatorOrdinal) switch
        {
            0 => definition.For(definition.Name, isNullable: false),
            > 0 => definition.For(definition.Name, isNullable: true),
            _ => definition,
        };
    }

    private static InvalidOperationException NotRegistered<TEntity>()
        where TEntity : class =>
        new(
            $"Entity '{typeof(TEntity).FullName}' has no mapping in this session factory. "
                + $"Expected a ClassMapping<{typeof(TEntity).Name}> (for example {typeof(TEntity).Name}Mapping) "
                + "registered by the callback passed to SessionFactory.Create, usually TorporMappings.AddTo."
        );

    /// <summary>
    /// Verifies every model against its entity, renders its SQL with the provider's dialect and
    /// builds the value conversions.
    /// </summary>
    /// <param name="catalog">The registrations; copied, not kept.</param>
    /// <param name="provider">The database provider.</param>
    /// <returns>The compiled catalog.</returns>
    /// <exception cref="AggregateException">One or more mappings do not match their entity.</exception>
    public static CompiledCatalog Compile(MappingCatalog catalog, DatabaseProvider provider)
    {
        var registrations = catalog.Models;
        var subclasses = catalog.Subclasses;

        VerifyAll(registrations);
        VerifyAssociationOwnership(registrations);

        var ranks = FlushRanks.Of(registrations);
        var edges = CollectionEdges.Of(registrations);
        var elementTables = ResolveElementTables(registrations);
        var slotCount = Math.Max(registrations.Length, subclasses.Length);
        var entities = new CompiledEntity?[slotCount];

        for (var index = 0; index < registrations.Length; index++)
        {
            if (registrations[index] is { } model)
            {
                var isTph = model.Shape.DiscriminatorOrdinal >= 0;

                entities[index] = new CompiledEntity(
                    model,
                    new EntityStatements(
                        edges.OwnerKeys[index]?.Shape ?? model.Shape,
                        provider.Dialect,
                        provider.Binder.Placeholders,
                        edges.Selections[index],
                        edges.OwnerKeys[index],
                        model.ColumnDefinitions,
                        elementTables[index],
                        concreteTypeCount: isTph ? model.ConcreteTypeCount : 1,
                        updatableColumnsFor: isTph ? model.UpdatableColumnsFor : null,
                        insertColumnsFor: isTph ? model.InsertColumnsFor : null
                    ),
                    ranks[index]
                );
            }
        }

        for (var index = 0; index < subclasses.Length; index++)
        {
            if (subclasses[index] is not { } entry)
            {
                continue;
            }

            if (entry.RootSlot >= registrations.Length || registrations[entry.RootSlot] is null)
            {
                if (entry.RootSlot < subclasses.Length && subclasses[entry.RootSlot] is { } parent)
                {
                    throw new InvalidOperationException(
                        $"Subclass '{entry.SubName}' cannot point to '{parent.SubName}', which is itself registered as a subclass. Register subclasses directly against the hierarchy root '{parent.RootName}'."
                    );
                }

                throw new InvalidOperationException(
                    $"Subclass '{entry.SubName}' references unregistered root entity '{entry.RootName}'."
                );
            }

            var rootCompiled = entities[entry.RootSlot]!;

            if (rootCompiled.Model.Shape.DiscriminatorOrdinal < 0)
            {
                throw new InvalidOperationException(
                    $"Subclass '{entry.SubName}' references root entity '{rootCompiled.Model.EntityName}', which is not a table-per-hierarchy root (DiscriminatorOrdinal is -1)."
                );
            }

            VerifyFilterType(entry, rootCompiled.Model);

            var subclassModel = entry.Create(
                entry.RootSlot,
                rootCompiled.Model,
                entry.Discriminator
            );

            entities[index] = new CompiledEntity(
                subclassModel,
                rootCompiled.Statements,
                rootCompiled.FlushRank,
                rootCompiled.ColumnMaps
            );
        }

        return new CompiledCatalog(
            entities,
            catalog.BuildConversions(),
            new MappedNames(provider.Dialect, ShapesOf(registrations, edges)),
            catalog.EnumColumns
        );
    }

    // A persistence that describes no column leaves the type to whoever registered the filter.
    private static void VerifyFilterType(SubclassEntry entry, EntityModel root)
    {
        if (root.ColumnDefinitions.Count == 0)
        {
            return;
        }

        var column = root.ColumnDefinitions[root.Shape.DiscriminatorOrdinal];

        if (!entry.Discriminator.CanFilter(column))
        {
            throw new InvalidOperationException(
                $"The discriminator filter of subclass '{entry.SubName}' does not hold the type of column '{column.Name}' of '{root.EntityName}', which stores {column.DatabaseType?.ToString() ?? column.ProviderType.Name}."
            );
        }
    }

    private static ElementTable[][] ResolveElementTables(ReadOnlySpan<EntityModel?> models)
    {
        var tables = new ElementTable[models.Length][];
        var claimed = new Dictionary<TableName, string>();

        foreach (var model in models)
        {
            if (model is null)
            {
                continue;
            }

            claimed[model.Shape.Table] = model.EntityName;
        }

        for (var index = 0; index < models.Length; index++)
        {
            if (models[index] is not { Associations.HasElementCollections: true } owner)
            {
                tables[index] = [];

                continue;
            }

            var edges = owner.Associations.ElementCollections;
            var resolved = new ElementTable[edges.Length];
            var defaultTenant = owner.Shape.IsTenantScoped
                ? owner.Shape.ColumnAt(owner.Shape.TenantOrdinal)
                : null;

            for (var edgeIndex = 0; edgeIndex < edges.Length; edgeIndex++)
            {
                var edge = edges[edgeIndex];

                if (edge.ForeignKey.Count != owner.Shape.KeyOrdinals.Length)
                {
                    throw new InvalidOperationException(
                        $"The element collection '{edge.Collection}' of '{owner.EntityName}' names {edge.ForeignKey.Count} foreign key column(s), but the owner key has {owner.Shape.KeyOrdinals.Length}."
                    );
                }

                if (!owner.Shape.IsTenantScoped && edge.TenantColumn is not null)
                {
                    throw new InvalidOperationException(
                        $"The element collection '{edge.Collection}' of global entity '{owner.EntityName}' cannot specify tenant column '{edge.TenantColumn}'."
                    );
                }

                var table = edge.ResolveTable(defaultTenant);

                if (!claimed.TryAdd(table.Table, $"{owner.EntityName}.{edge.Collection}"))
                {
                    throw new InvalidOperationException(
                        $"The element collection table '{table.Table}' of '{owner.EntityName}.{edge.Collection}' collides with '{claimed[table.Table]}'."
                    );
                }

                resolved[edgeIndex] = table;
            }

            tables[index] = resolved;
        }

        return tables;
    }

    /// <summary>
    /// The shape of every entity, which a generated columns class and generated persistence hold,
    /// and the shape a child that owns a key column derives for its statements (ADR-0019), so a
    /// mapped name resolves from either.
    /// </summary>
    private static List<EntityShape> ShapesOf(
        ReadOnlySpan<EntityModel?> models,
        ResolvedEdges edges
    )
    {
        var shapes = new List<EntityShape>();

        for (var index = 0; index < models.Length; index++)
        {
            if (models[index] is not { } model)
            {
                continue;
            }

            shapes.Add(model.Shape);

            if (edges.OwnerKeys[index] is { } ownerKey)
            {
                shapes.Add(ownerKey.Shape);
            }
        }

        return shapes;
    }

    private static void VerifyAssociationOwnership(ReadOnlySpan<EntityModel?> models)
    {
        foreach (var owner in models)
        {
            if (owner is null)
            {
                continue;
            }

            foreach (var edge in owner.Associations.ManyToOne)
            {
                // By exact name, as the shape resolves its key, version and tenant columns, and as
                // the statements quote them. A table cannot declare two columns that differ only in
                // letter case (EntityShape.Create, TORP0026), so no other spelling of the tenant
                // column can be one of its columns. Whether an edge names a column of the table at
                // all is not checked here.
                if (
                    owner.Shape.IsTenantScoped
                    && edge.Columns.Contains(owner.Shape.ColumnAt(owner.Shape.TenantOrdinal))
                )
                {
                    throw new InvalidOperationException(
                        $"Association of '{owner.EntityName}' cannot use column '{owner.Shape.ColumnAt(owner.Shape.TenantOrdinal)}' as both tenant ownership and foreign key."
                    );
                }

                if (!owner.Shape.IsTenantScoped)
                {
                    VerifyGlobalTarget(owner, edge.Target, models);
                }

                VerifyReferenceKey(owner, edge, models);
                VerifyReferenceIdentifier(owner, edge, models);
            }

            foreach (var edge in owner.Associations.OneToMany)
            {
                if (!owner.Shape.IsTenantScoped)
                {
                    VerifyGlobalTarget(owner, edge.Child, models);
                }
            }
        }
    }

    /// <summary>
    /// A reference names one column per column of its target's key, in order, as a collection does.
    /// The generator refuses it at build time; this is the guard of a hand-built catalog.
    /// </summary>
    private static void VerifyReferenceKey(
        EntityModel owner,
        ManyToOneEdge edge,
        ReadOnlySpan<EntityModel?> models
    )
    {
        foreach (var target in models)
        {
            if (
                target?.EntityType == edge.Target
                && edge.Columns.Count != target.Shape.KeyOrdinals.Length
            )
            {
                throw new InvalidOperationException(
                    $"The reference of '{owner.EntityName}' to '{target.EntityName}' names {edge.Columns.Count} key column(s) {edge.Columns}, but '{target.EntityName}' has {target.Shape.KeyOrdinals.Length} key column(s); a many-to-one names one column per leaf of its target's key, in order."
                );
            }
        }
    }

    /// <summary>
    /// A full reference's field closes the identifier type of its target; it must be the identifier
    /// the target's own mapping declares (ADR-0022, Decision 4), or loading would key the wrong type.
    /// </summary>
    private static void VerifyReferenceIdentifier(
        EntityModel owner,
        ManyToOneEdge edge,
        ReadOnlySpan<EntityModel?> models
    )
    {
        if (edge.Field is not { } field)
        {
            return;
        }

        foreach (var candidate in models)
        {
            if (candidate is null || candidate.EntityType != edge.Target)
            {
                continue;
            }

            if (candidate.IdType != field.IdType)
            {
                throw new InvalidOperationException(
                    $"The reference to '{candidate.EntityName}' of entity '{owner.EntityName}' is keyed by '{field.IdType}', but '{candidate.EntityName}' is identified by '{candidate.IdType}'."
                );
            }
        }
    }

    private static void VerifyGlobalTarget(
        EntityModel owner,
        Type target,
        ReadOnlySpan<EntityModel?> models
    )
    {
        foreach (var candidate in models)
        {
            if (candidate is { Shape.IsTenantScoped: true } && candidate.EntityType == target)
            {
                throw new InvalidOperationException(
                    $"Global entity '{owner.EntityName}' cannot associate with tenant-scoped entity '{candidate.EntityName}'."
                );
            }
        }
    }
}
