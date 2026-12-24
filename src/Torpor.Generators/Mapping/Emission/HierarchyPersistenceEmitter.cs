using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes, for the root of a table-per-hierarchy mapping (ADR-0034), the one snapshot struct and the
/// one persistence class that serve every type of the hierarchy. It orders the members of the
/// runtime contract; the writers it calls own their bodies, and share the flat ones.
/// </summary>
internal sealed class HierarchyPersistenceEmitter
{
    private readonly EntityMap _map;
    private readonly HierarchyLayout _layout;
    private readonly string _contract;
    private readonly CodeWriter _code = new();

    private HierarchyPersistenceEmitter(EntityMap map)
    {
        _map = map;
        _layout = new HierarchyLayout(map);

        _contract =
            $"{TorporRuntime.EntityPersistence}<{map.EntityType}, {map.Identity.FieldType}, {map.SnapshotType}>";
    }

    private HierarchyAssociationWriter Associations => new(_code, _layout, _contract);

    public static string Emit(EntityMap map)
    {
        var emitter = new HierarchyPersistenceEmitter(map);

        emitter.WriteFile();

        return emitter._code.ToString();
    }

    private void WriteFile()
    {
        var dirtyCheck = new HierarchyDirtyCheckWriter(_code, _layout, _contract);

        FileHeaderWriter.Write(_code, _map);

        dirtyCheck.WriteSnapshot();
        _code.Line();

        _code.Line(
            $"/// <summary>Generated persistence code for the hierarchy of <see cref=\"{_map.EntityType}\"/>.</summary>"
        );

        _code.Line(GeneratedSyntax.Attribute);
        _code.Open($"internal sealed class {_map.PersistenceType} : {_contract}");

        var discriminator = new HierarchyDiscriminatorWriter(_code, _layout, _contract);

        WriteTable(discriminator);
        _code.Line();
        WriteReads(discriminator, dirtyCheck);
        _code.Line();
        WriteWrites(dirtyCheck);
        _code.Line();
        WriteSupport();
        _code.Close();
    }

    /// <summary>The shape, the column definitions, the types and their discriminator values.</summary>
    private void WriteTable(HierarchyDiscriminatorWriter discriminator)
    {
        var shape = new ShapeWriter(_code, _map);
        var columns = _map.ShapeColumns.ToList();
        var ordinal = _layout.DiscriminatorOrdinal;

        shape.WriteShapeField(
            columns,
            $"rootColumnCount: {ordinal}, discriminatorOrdinal: {ordinal}"
        );

        shape.WriteColumnDefinitionsField(columns);
        Associations.WriteField();
        _code.Line();
        discriminator.WriteValues();
        _code.Line();
        _code.Line($"private {_map.PersistenceType}() {{ }}");
        _code.Line();
        shape.WriteProperties(_contract);
        _code.Line();
        Associations.WriteProperty();
        _code.Line();
        discriminator.WriteTypeTags();
    }

    private void WriteReads(
        HierarchyDiscriminatorWriter discriminator,
        HierarchyDirtyCheckWriter dirtyCheck
    )
    {
        var identity = new IdentityWriter(_code, _layout.Root, _contract);
        var version = new VersionLifecycleWriter(_code, _layout.Root, _contract);
        var read = new HierarchyReadWriter(_code, _layout, discriminator, _contract);

        identity.WriteReadId();
        _code.Line();
        read.WriteHydrate();
        _code.Line();
        read.WriteRefresh();
        _code.Line();
        discriminator.WriteVerifyTypeTag();
        _code.Line();
        version.WriteRefreshVersion();
        _code.Line();
        version.WriteMatchesRowVersion();
        _code.Line();
        dirtyCheck.WriteCapture();
        _code.Line();
        identity.WriteIdOf();
    }

    private void WriteWrites(HierarchyDirtyCheckWriter dirtyCheck)
    {
        var identity = new IdentityWriter(_code, _layout.Root, _contract);
        var version = new VersionLifecycleWriter(_code, _layout.Root, _contract);

        var tenant = new TenantWriter(
            _code,
            _layout.Root,
            _contract,
            _layout.SupportsUpdateSlices,
            Associations.WriteTenantDispatch
        );

        var statements = new HierarchyStatementWriter(_code, _layout, _contract);

        tenant.WriteEnsureTenant();
        _code.Line();
        tenant.WriteFillTenant();
        _code.Line();
        dirtyCheck.WriteChanges();
        _code.Line();
        identity.WriteBindId();
        _code.Line();
        statements.WriteBindInsert();
        _code.Line();
        statements.WriteBindUpdate();
        _code.Line();
        statements.WriteColumnSets();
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
    }

    /// <summary>The members without rows of their own: associations, slices, verification and accessors.</summary>
    private void WriteSupport()
    {
        var associations = Associations;
        var members = _layout.Members.Select(member => member.Writer).ToList();

        List<ICollectionWriter> collections =
        [
            .. _layout.Collections.Select(collection => collection.Writer),
            .. _layout.ManyToMany,
        ];

        var elements = _layout.ElementCollections.Select(element => element.Writer).ToList();

        associations.WriteLoaderAttachment();
        associations.WriteCascade();
        new HierarchySliceWriter(_code, _layout, _contract).Write();
        _code.Line();

        var verification = new MappingVerificationWriter(
            _code,
            _map,
            _contract,
            members,
            collections,
            elements,
            constructors: _layout
                .Types.Select(type => new ConstructorProbe(type.EntityName, type.Instantiate))
                .ToList()
        );

        verification.WriteVerify();
        _code.Line();
        verification.WriteProbes();

        foreach (var element in elements)
        {
            _code.Line();
            element.WriteHelpers(_code);
        }

        associations.WriteTenantChecks();
        _code.Line();
        ConversionHelperWriter.Write(_code);
        _code.Line();
        WriteProbeInstance();
        _code.Line();

        AccessorsWriter.Write(
            _code,
            _layout.Types.Select(type => new ConstructorAccessor(
                type.EntityType,
                type.Instantiate
            )),
            members,
            collections,
            elements
        );
    }

    /// <summary>
    /// A new instance of a type of the hierarchy for the startup probe of a reference to it
    /// (ADR-0022, Decision 2): the first concrete type that is one.
    /// </summary>
    private void WriteProbeInstance()
    {
        _code.Open(
            $"internal static TTarget {ProbeInstance}<TTarget>() where TTarget : {_map.EntityType}"
        );

        foreach (var (type, probed) in _layout.ProbedTypes)
        {
            _code.Open($"if (typeof(TTarget) == typeof({type}))");

            _code.Line(
                $"return (TTarget)({_map.EntityType}){AccessorsClass}.{probed.Instantiate}();"
            );

            _code.Close();
        }

        _code.Line();

        _code.Line(
            $"throw new global::System.InvalidOperationException({GeneratedSyntax.Literal($"No type of {_map.EntityDisplayName} to probe.")});"
        );

        _code.Close();
    }
}
