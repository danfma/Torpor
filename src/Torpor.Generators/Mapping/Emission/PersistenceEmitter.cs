using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes, for one flat mapping, the <c>&lt;Stem&gt;Snapshot</c> struct and the <c>&lt;Stem&gt;Persistence</c>
/// class, which implements the runtime contract <c>IEntityPersistence</c> explicitly (ADR-0004,
/// Decision 4): the shape, the key read and hydration through a column map (ADR-0006, Decision 8),
/// snapshot capture, the changed-column mask, parameter binding, startup verification and the
/// <c>[UnsafeAccessor]</c> declarations they use.
/// </summary>
internal sealed class PersistenceEmitter
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string Sink = $"{TorporRuntime.ParameterSink} sink";

    private readonly EntityMap _map;
    private readonly EmittedEntity _entity;
    private readonly List<ICollectionWriter> _collections;
    private readonly List<ElementCollectionMemberWriter> _elementCollections;
    private readonly List<ICollectionWriter> _manyToMany;
    private readonly CodeWriter _code = new();

    private PersistenceEmitter(EntityMap map)
    {
        _map = map;
        _entity = EmittedEntity.Flat(map);

        _collections = map
            .Collections.OrderBy(collection => collection.Index)
            .Select(collection =>
                (ICollectionWriter)
                    new CollectionMemberWriter(collection, map.EntityType, map.Identity)
            )
            .ToList();

        _elementCollections = map
            .ElementCollections.OrderBy(bag => bag.Index)
            .Select(bag => new ElementCollectionMemberWriter(bag, map.EntityType, map.Identity))
            .ToList();

        _manyToMany = map
            .ManyToMany.OrderBy(collection => collection.Index)
            .Select(collection => (ICollectionWriter)new ManyToManyMemberWriter(collection, map))
            .ToList();
    }

    private string SeeEntity => $"<see cref=\"{_map.EntityType}\"/>";

    /// <summary>The reader and column-map parameters of <c>ReadId</c> and <c>Hydrate</c>.</summary>
    private static string ColumnMapParameters =>
        $"{GeneratedSyntax.DataReader} {ReaderParameter}, TColumns {ColumnsParameter}";

    /// <summary>The closed runtime contract, the prefix of every explicit implementation.</summary>
    private string Contract =>
        $"{TorporRuntime.EntityPersistence}<{_map.EntityType}, {_map.Identity.FieldType}, {_map.SnapshotType}>";

    public static string HintName(EntityMap map) => $"{map.MappingMetadataName}.g.cs";

    public static string Emit(EntityMap map)
    {
        var emitter = new PersistenceEmitter(map);

        emitter.WriteFile();

        return emitter._code.ToString();
    }

    private void WriteFile()
    {
        FileHeaderWriter.Write(_code, _map);

        if (_map.IsMutable)
        {
            SnapshotWriter.Write(_code, _map, _map.Members.Select(SnapshotField.Of).ToList());
        }
        else
        {
            SnapshotWriter.WriteEmpty(_code, _map);
        }

        _code.Line();
        WritePersistence();
    }

    private void WritePersistence()
    {
        var identity = new IdentityWriter(_code, _entity, Contract);
        var version = new VersionLifecycleWriter(_code, _entity, Contract);
        var tenant = new TenantWriter(_code, _entity, Contract, _entity.SupportsUpdateSlices);

        _code.Line($"/// <summary>Generated persistence code for {SeeEntity}.</summary>");
        _code.Line(GeneratedSyntax.Attribute);
        _code.Open($"internal sealed class {_map.PersistenceType} : {Contract}");
        var shape = new ShapeWriter(_code, _map);

        var associations = new AssociationMembersWriter(
            _code,
            _map.EntityType,
            _entity.Members,
            Contract,
            _collections,
            _elementCollections,
            _manyToMany
        );

        shape.WriteShapeField(_map.Columns.ToList(), hierarchyArguments: null);
        shape.WriteColumnDefinitionsField(_map.Columns.ToList());
        associations.WriteField();
        _code.Line();
        _code.Line($"private {_map.PersistenceType}() {{ }}");
        _code.Line();
        shape.WriteProperties(Contract);
        _code.Line();
        associations.WriteProperty();
        _code.Line();
        identity.WriteReadId();
        _code.Line();
        WriteHydrate();
        _code.Line();
        WriteRefresh();
        _code.Line();
        version.WriteRefreshVersion();
        _code.Line();
        version.WriteMatchesRowVersion();
        _code.Line();
        WriteCapture();
        _code.Line();
        identity.WriteIdOf();
        _code.Line();
        tenant.WriteEnsureTenant();
        _code.Line();
        tenant.WriteFillTenant();
        _code.Line();
        WriteChanges();
        _code.Line();
        identity.WriteBindId();
        _code.Line();
        WriteBindInsert();
        _code.Line();
        WriteBindUpdate();
        _code.Line();
        version.WriteBindVersion();
        _code.Line();
        version.WriteAdvanceVersion();
        _code.Line();
        version.WriteAcceptGeneratedVersion();
        _code.Line();
        version.WriteAcceptInsertedVersion();
        _code.Line();
        version.WriteVerifyGeneratedVersion();
        _code.Line();
        associations.WriteAttachLoaders();
        associations.WriteCascadeCollections();
        WriteUpdateSlices();
        _code.Line();
        WriteVerification();
        _code.Line();
        ConversionHelperWriter.Write(_code);
        _code.Line();
        WriteProbeInstance();
        _code.Line();
        WriteAccessors();
        _code.Close();
    }

    /// <summary>
    /// A new instance for the startup probe of a reference type that targets this entity (ADR-0022,
    /// Decision 2): the owner's persistence builds its probe values through the target's own
    /// constructor accessor, the one hydration uses, which only this class can reach.
    /// </summary>
    private void WriteProbeInstance() =>
        _code.Line(
            $"internal static {_map.EntityType} {ProbeInstance}() => {AccessorsClass}.{Instantiate}();"
        );

    private void WriteHydrate()
    {
        var parameters = $"{ColumnMapParameters}, {_map.Identity.FieldType} id";

        _code.Line(InheritDoc);
        _code.Open($"static {_map.EntityType} {Contract}.Hydrate<TColumns>({parameters})");
        Body.WriteHydration($"{AccessorsClass}.{Instantiate}()");
        _code.Close();
    }

    private void WriteRefresh()
    {
        _code.Line(InheritDoc);

        _code.Open(
            $"static void {Contract}.Refresh<TColumns>({_map.EntityType} target, {ColumnMapParameters})"
        );

        Body.WriteRefresh($"{AccessorsClass}.{Instantiate}()", "target");
        _code.Close();
    }

    private void WriteCapture()
    {
        if (!_map.IsMutable)
        {
            _code.Line(InheritDoc);

            _code.Line(
                $"static {_map.SnapshotType} {Contract}.Capture({_map.EntityType} entity) => default;"
            );

            return;
        }

        var arguments = string.Join(
            ", ",
            _entity.Members.Select(member => member.Writer.SnapshotValue())
        );

        _code.Line(InheritDoc);
        _code.Open($"static {_map.SnapshotType} {Contract}.Capture({_map.EntityType} entity)");
        _code.Line($"return new {_map.SnapshotType}({arguments});");
        _code.Close();
    }

    private void WriteChanges()
    {
        var parameters = $"{_map.EntityType} entity, in {_map.SnapshotType} snapshot";

        if (!_map.IsMutable)
        {
            // An immutable entity is never compared: nothing of it ever changes (ADR-0032, Decision 7).
            _code.Line(InheritDoc);

            _code.Line(
                $"static {TorporRuntime.ColumnSet} {Contract}.Changes({parameters}) => default;"
            );

            return;
        }

        _code.Line(InheritDoc);
        _code.Open($"static {TorporRuntime.ColumnSet} {Contract}.Changes({parameters})");
        Body.WriteChanges();
        _code.Close();
    }

    private void WriteBindInsert()
    {
        _code.Line(InheritDoc);
        _code.Open($"static void {Contract}.BindInsert({_map.EntityType} entity, {Sink})");
        Body.WriteInsert();
        _code.Close();
    }

    private void WriteBindUpdate()
    {
        var parameters =
            $"{_map.EntityType} entity, {TorporRuntime.ColumnSet} changes, {TorporRuntime.VersionWrite} version, {Sink}";

        if (!_map.IsMutable)
        {
            WriteRefusedUpdate(parameters);

            return;
        }

        _code.Line(InheritDoc);
        _code.Open($"static void {Contract}.BindUpdate({parameters})");
        Body.WriteUpdate();
        _code.Close();
    }

    /// <summary>
    /// The <c>BindUpdate</c> of an immutable entity (ADR-0032, Decision 7): the session never updates
    /// it, so a call is a contract violation, named for the entity.
    /// </summary>
    private void WriteRefusedUpdate(string parameters)
    {
        _code.Line(InheritDoc);
        _code.Open($"static void {Contract}.BindUpdate({parameters})");
        RefusedUpdateWriter.WriteBody(_code, _map);
        _code.Close();
    }

    private void WriteUpdateSlices()
    {
        if (!_entity.SupportsUpdateSlices)
        {
            return;
        }

        _code.Line();
        _code.Line(InheritDoc);
        _code.Line($"static bool {Contract}.SupportsUpdateSlices => true;");
        _code.Line();
        _code.Line(InheritDoc);

        _code.Open(
            $"static {TorporRuntime.ColumnSliceLease} {Contract}.BindUpdateSlices({UpdateSliceWriter.Parameters(_map.EntityType)})"
        );

        new UpdateSliceWriter(_code, _entity).Write(() => _code.Line("var entity = entities[i];"));

        _code.Close();
    }

    private void WriteVerification()
    {
        var writers = _entity.Members.Select(member => member.Writer).ToList();

        var verification = new MappingVerificationWriter(
            _code,
            _map,
            Contract,
            writers,
            [.. _collections, .. _manyToMany],
            _elementCollections
        );

        verification.WriteVerify();
        _code.Line();
        verification.WriteProbes();

        foreach (var element in _elementCollections)
        {
            _code.Line();
            element.WriteHelpers(_code);
        }
    }

    private void WriteAccessors() =>
        AccessorsWriter.Write(
            _code,
            [new ConstructorAccessor(_map.EntityType, Instantiate)],
            _entity.Members.Select(member => member.Writer),
            [.. _collections, .. _manyToMany],
            _elementCollections
        );

    private EntityBodyWriter Body => new(_code, _entity);
}
