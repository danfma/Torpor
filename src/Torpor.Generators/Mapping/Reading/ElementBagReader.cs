using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Documents;
using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Reads and validates <c>Bag&lt;TElement&gt;</c> element collections (ADR-0036), keeping
/// <see cref="MappingReader"/>'s dispatch minimal. Cross-entity table collisions are checked in
/// <see cref="ValidateTables"/> once all mappings in the compilation are known.
/// </summary>
internal sealed class ElementBagReader
{
    private const string MapParameter = "map";

    private static readonly ImmutableHashSet<string> DisallowedModifiers = ImmutableHashSet.Create(
        StringComparer.Ordinal,
        JsonbStorageReader.AsJsonb,
        TorporNames.DeclaredOn,
        TorporNames.Columns,
        TorporNames.KeyOnly,
        TorporNames.ManyToOne,
        TorporNames.Id,
        TorporNames.Version,
        TorporNames.OneToMany,
        TorporNames.Bag,
        TorporNames.Inverse,
        TorporNames.Cascade
    );

    private readonly SemanticModel _model;
    private readonly INamedTypeSymbol _entity;
    private readonly GeneratedMemberNames _memberNames;
    private readonly EnumStorageReader _enums;
    private readonly Func<InvocationExpressionSyntax, IMethodSymbol?> _boundMethod;
    private readonly Func<ITypeSymbol, bool> _isEquatableToItself;
    private readonly Action<ITypeSymbol, SyntaxNode> _requireVisible;
    private readonly Func<InvocationExpressionSyntax, IMethodSymbol, List<string>?> _columnNamesOf;
    private readonly Action<DiagnosticDescriptor, SyntaxNode, string[]> _report;
    private readonly Action<ITypeSymbol, string, ITypeSymbol?> _useField;
    private readonly Action<IFieldSymbol?> _useStructField;
    private readonly bool _readsFieldUse;
    private readonly CancellationToken _cancellation;
    private readonly List<PendingBag> _pending = [];
    private readonly List<ElementBagMap> _maps = [];

    public ElementBagReader(
        SemanticModel model,
        INamedTypeSymbol entity,
        GeneratedMemberNames memberNames,
        EnumStorageReader enums,
        Func<InvocationExpressionSyntax, IMethodSymbol?> boundMethod,
        Func<ITypeSymbol, bool> isEquatableToItself,
        Action<ITypeSymbol, SyntaxNode> requireVisible,
        Func<InvocationExpressionSyntax, IMethodSymbol, List<string>?> columnNamesOf,
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
        Action<ITypeSymbol, string, ITypeSymbol?> useField,
        Action<IFieldSymbol?> useStructField,
        bool readsFieldUse,
        CancellationToken cancellation
    )
    {
        _model = model;
        _entity = entity;
        _memberNames = memberNames;
        _enums = enums;
        _boundMethod = boundMethod;
        _isEquatableToItself = isEquatableToItself;
        _requireVisible = requireVisible;
        _columnNamesOf = columnNamesOf;
        _report = report;
        _useField = useField;
        _useStructField = useStructField;
        _readsFieldUse = readsFieldUse;
        _cancellation = cancellation;
    }

    public EquatableArray<ElementBagMap> Maps => EquatableArray.From(_maps);

    public void Add(BagCall root, IReadOnlyList<BagCall> modifiers)
    {
        var elementType = root.Method.TypeArguments[0];

        if (elementType is ITypeParameterSymbol or IErrorTypeSymbol)
        {
            return;
        }

        var fieldName = ReadFieldName(root, elementType);

        if (fieldName is null)
        {
            return;
        }

        var name = GeneratedMemberNames.Of(fieldName);

        if (!_memberNames.AcceptsCollection(name))
        {
            _report(
                MappingDiagnostics.InvalidElementBagField,
                root.Call,
                [fieldName, TypeDisplay.Readable(elementType)]
            );

            return;
        }

        var hasError = false;

        if (!ValidateFieldOnEntity(root.Call, fieldName, elementType))
        {
            hasError = true;
        }

        var nullableElement = IsNullableElement(elementType);

        if (nullableElement)
        {
            _report(
                MappingDiagnostics.NullableElementBagType,
                root.Call,
                [fieldName, TypeDisplay.Readable(elementType)]
            );

            hasError = true;
        }
        else if (
            elementType.IsReferenceType
            && elementType.NullableAnnotation == NullableAnnotation.None
        )
        {
            _report(
                MappingDiagnostics.ObliviousNullability,
                root.Call,
                [$"element collection '{fieldName}'", TypeDisplay.Readable(elementType)]
            );

            hasError = true;
        }

        _requireVisible(elementType, root.Call);

        string? schema = null;
        var schemaDeclared = false;
        string? table = null;
        var tableDeclared = false;
        List<string>? keyColumns = null;
        var keyDeclared = false;
        string? explicitTenantColumn = null;
        var tenantDeclared = false;
        var batchSize = 1;
        var batchSizeDeclared = false;
        var optimisticLock = true;
        var optimisticLockDeclared = false;
        var explicitOptimisticLockTrue = false;
        BagCall? elementCall = null;
        BagCall? componentCall = null;

        foreach (var modifier in modifiers)
        {
            switch (modifier.Method.Name)
            {
                case TorporNames.Schema:
                    if (schemaDeclared)
                    {
                        _report(MappingDiagnostics.MultipleSchemas, modifier.Call, []);
                        hasError = true;
                    }
                    else
                    {
                        schemaDeclared = true;
                        schema = ReadTableOrSchemaName(modifier, fieldName, "schema");

                        if (schema is null)
                        {
                            hasError = true;
                        }
                    }

                    break;

                case TorporNames.Table:
                    if (tableDeclared)
                    {
                        _report(
                            MappingDiagnostics.InvalidElementBagTable,
                            modifier.Call,
                            [fieldName, ".Table(...) may be called at most once"]
                        );

                        hasError = true;
                    }
                    else
                    {
                        tableDeclared = true;
                        table = ReadTableOrSchemaName(modifier, fieldName, "table");

                        if (table is null)
                        {
                            hasError = true;
                        }
                    }

                    break;

                case TorporNames.Key:
                    if (keyDeclared)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.Key]
                        );
                        hasError = true;
                    }
                    else
                    {
                        keyDeclared = true;
                        keyColumns = _columnNamesOf(modifier.Call, modifier.Method);

                        if (keyColumns is null)
                        {
                            hasError = true;
                        }
                    }

                    break;

                case TorporNames.TenantColumn:
                    if (tenantDeclared)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.TenantColumn]
                        );

                        hasError = true;
                    }
                    else
                    {
                        tenantDeclared = true;
                        explicitTenantColumn = ReadTenantColumnName(modifier, fieldName);

                        if (explicitTenantColumn is null)
                        {
                            hasError = true;
                        }
                    }

                    break;

                case TorporNames.BatchSize:
                    if (batchSizeDeclared)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.BatchSize]
                        );

                        hasError = true;
                    }
                    else
                    {
                        batchSizeDeclared = true;
                        var parsed = ReadBatchSize(modifier, fieldName);

                        if (parsed is null)
                        {
                            hasError = true;
                        }
                        else
                        {
                            batchSize = parsed.Value;
                        }
                    }

                    break;

                case TorporNames.OptimisticLock:
                    if (optimisticLockDeclared)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.OptimisticLock]
                        );

                        hasError = true;
                    }
                    else
                    {
                        optimisticLockDeclared = true;
                        var parsed = ReadOptimisticLock(modifier, fieldName);

                        if (parsed is null)
                        {
                            hasError = true;
                        }
                        else
                        {
                            optimisticLock = parsed.Value;
                            explicitOptimisticLockTrue = parsed.Value;
                        }
                    }

                    break;

                case TorporNames.Element:
                    if (elementCall is not null)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.Element]
                        );

                        hasError = true;
                    }
                    else
                    {
                        elementCall = modifier;
                    }

                    break;

                case TorporNames.Component:
                    if (componentCall is not null)
                    {
                        _report(
                            MappingDiagnostics.RepeatedSetting,
                            modifier.Call,
                            [TorporNames.Component]
                        );

                        hasError = true;
                    }
                    else
                    {
                        componentCall = modifier;
                    }

                    break;

                default:
                    _report(
                        MappingDiagnostics.DisallowedElementBagModifier,
                        modifier.Call,
                        [
                            fieldName,
                            modifier.Method.Name,
                            "this modifier is not supported on element collections",
                        ]
                    );

                    hasError = true;

                    break;
            }
        }

        if (!tableDeclared)
        {
            _report(
                MappingDiagnostics.InvalidElementBagTable,
                root.Call,
                [fieldName, "missing required .Table(...) call"]
            );

            hasError = true;
        }

        if (!keyDeclared)
        {
            _report(MappingDiagnostics.ElementBagWithoutKey, root.Call, [fieldName]);
            hasError = true;
        }

        var isComponent = componentCall is not null;

        if ((elementCall is null) == (componentCall is null))
        {
            _report(MappingDiagnostics.ElementBagShapeConflict, root.Call, [fieldName]);
            hasError = true;
        }

        if (
            !nullableElement && !ValidateElementType(root.Call, fieldName, elementType, isComponent)
        )
        {
            hasError = true;
        }

        var columns = new List<MappedColumn>();
        var leafFields = new List<IFieldSymbol>();

        if (elementCall is { } elem && componentCall is null)
        {
            if (ReadElementLambda(elem, fieldName, elementType) is { } column)
            {
                columns.Add(column);
            }
            else
            {
                hasError = true;
            }
        }
        else if (componentCall is { } comp && elementCall is null)
        {
            if (elementType is INamedTypeSymbol component && component.IsValueType)
            {
                if (ReadComponentLambda(comp, fieldName, name, component, leafFields) is { } parsed)
                {
                    columns.AddRange(parsed);
                }
                else
                {
                    hasError = true;
                }
            }
            else
            {
                hasError = true;
            }
        }

        _pending.Add(
            new PendingBag(
                root.Call,
                name,
                fieldName,
                elementType,
                isComponent,
                schema,
                table,
                keyColumns,
                explicitTenantColumn,
                tenantDeclared,
                batchSize,
                optimisticLock,
                explicitOptimisticLockTrue,
                columns,
                leafFields,
                hasError
            )
        );
    }

    public void Validate(
        ClassDeclarationSyntax declaration,
        MappedTable? entityTable,
        int idLeafCount,
        MemberMap? ownerTenant,
        MemberMap? version,
        bool mutable,
        IReadOnlyList<MemberMap> members,
        IReadOnlyList<CollectionMap> collections
    )
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var seenTables =
            new List<(MappedTable Table, string Label, InvocationExpressionSyntax Call)>();

        if (entityTable is not null)
        {
            seenTables.Add((entityTable, $"entity table '{entityTable.Display}'", null!));
        }

        var takenAccessors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in members)
        {
            foreach (var accessor in member.AccessorNames)
            {
                takenAccessors[accessor] = accessor;
            }
        }

        foreach (var collection in collections)
        {
            foreach (var accessor in collection.AccessorNames)
            {
                takenAccessors[accessor] = accessor;
            }
        }

        for (var index = 0; index < _pending.Count; index++)
        {
            var bag = _pending[index];
            var hasError = bag.HasError;

            if (bag.KeyColumns is { } keys)
            {
                if (idLeafCount > 0 && keys.Count != idLeafCount)
                {
                    _report(
                        MappingDiagnostics.KeyColumnCountMismatch,
                        bag.Call,
                        [
                            bag.FieldName,
                            keys.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            TypeDisplay.Readable(_entity),
                            idLeafCount.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        ]
                    );

                    hasError = true;
                }

                ReportCaseOnlyDuplicates(bag.Call, keys);
            }

            if (bag.TenantDeclared && ownerTenant is null)
            {
                _report(
                    MappingDiagnostics.InvalidElementBagTenantColumn,
                    bag.Call,
                    [bag.FieldName, $"owner '{_entity.Name}' has no TenantId(...) mapping"]
                );

                hasError = true;
            }

            var effectiveTenant = bag.ExplicitTenantColumn ?? ownerTenant?.Columns[0].ColumnName;

            if (effectiveTenant is not null && bag.KeyColumns is { } tenantKeys)
            {
                foreach (var key in tenantKeys)
                {
                    if (string.Equals(key, effectiveTenant, StringComparison.Ordinal))
                    {
                        _report(
                            MappingDiagnostics.InvalidElementBagTenantColumn,
                            bag.Call,
                            [
                                bag.FieldName,
                                $"tenant column '{effectiveTenant}' collides with key column '{key}'",
                            ]
                        );

                        hasError = true;
                    }
                    else if (
                        string.Equals(key, effectiveTenant, StringComparison.OrdinalIgnoreCase)
                    )
                    {
                        _report(
                            MappingDiagnostics.ColumnsDifferOnlyInCase,
                            bag.Call,
                            [$"'{key}', '{effectiveTenant}'"]
                        );

                        hasError = true;
                    }
                }
            }

            if (bag.Columns.Count > 0)
            {
                var diagnostic = bag.IsComponent
                    ? MappingDiagnostics.InvalidElementComponent
                    : MappingDiagnostics.InvalidElementBagColumn;

                foreach (var column in bag.Columns)
                {
                    if (bag.KeyColumns is { } colKeys)
                    {
                        foreach (var key in colKeys)
                        {
                            if (string.Equals(key, column.ColumnName, StringComparison.Ordinal))
                            {
                                _report(
                                    diagnostic,
                                    bag.Call,
                                    [
                                        bag.FieldName,
                                        $"column '{column.ColumnName}' collides with key column '{key}'",
                                    ]
                                );

                                hasError = true;
                            }
                            else if (
                                string.Equals(
                                    key,
                                    column.ColumnName,
                                    StringComparison.OrdinalIgnoreCase
                                )
                            )
                            {
                                _report(
                                    MappingDiagnostics.ColumnsDifferOnlyInCase,
                                    bag.Call,
                                    [$"'{key}', '{column.ColumnName}'"]
                                );

                                hasError = true;
                            }
                        }
                    }

                    if (effectiveTenant is not null)
                    {
                        if (
                            string.Equals(
                                effectiveTenant,
                                column.ColumnName,
                                StringComparison.Ordinal
                            )
                        )
                        {
                            _report(
                                diagnostic,
                                bag.Call,
                                [
                                    bag.FieldName,
                                    $"column '{column.ColumnName}' collides with tenant column '{effectiveTenant}'",
                                ]
                            );

                            hasError = true;
                        }
                        else if (
                            string.Equals(
                                effectiveTenant,
                                column.ColumnName,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                        {
                            _report(
                                MappingDiagnostics.ColumnsDifferOnlyInCase,
                                bag.Call,
                                [$"'{effectiveTenant}', '{column.ColumnName}'"]
                            );

                            hasError = true;
                        }
                    }
                }
            }

            if (bag.Table is { } tableName)
            {
                var mappedTable = new MappedTable(bag.Schema, tableName);

                foreach (var (other, label, _) in seenTables)
                {
                    if (
                        string.Equals(
                            other.Schema ?? "",
                            mappedTable.Schema ?? "",
                            StringComparison.Ordinal
                        ) && string.Equals(other.Name, mappedTable.Name, StringComparison.Ordinal)
                    )
                    {
                        _report(
                            MappingDiagnostics.ElementBagTableCollision,
                            bag.Call,
                            [mappedTable.Display, bag.FieldName, label]
                        );

                        hasError = true;
                    }
                    else if (
                        string.Equals(
                            other.Schema ?? "",
                            mappedTable.Schema ?? "",
                            StringComparison.OrdinalIgnoreCase
                        )
                        && string.Equals(
                            other.Name,
                            mappedTable.Name,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        _report(
                            MappingDiagnostics.ColumnsDifferOnlyInCase,
                            bag.Call,
                            [$"'{other.Display}', '{mappedTable.Display}'"]
                        );

                        hasError = true;
                    }
                }

                seenTables.Add((mappedTable, $"element collection '{bag.FieldName}'", bag.Call));
            }

            var accessors = bag.IsComponent
                ? bag.Columns.Select(c => bag.Name + c.Name).Prepend(bag.Name)
                : [bag.Name];

            foreach (var accessor in accessors)
            {
                if (takenAccessors.TryGetValue(accessor, out var existing))
                {
                    _report(
                        MappingDiagnostics.DuplicateMember,
                        declaration,
                        [$"'{existing}', '{accessor}'"]
                    );

                    hasError = true;
                }
                else
                {
                    takenAccessors[accessor] = accessor;
                }
            }

            if (bag.ExplicitOptimisticLockTrue && (!mutable || version is null))
            {
                _report(
                    MappingDiagnostics.IneffectiveElementOptimisticLock,
                    bag.Call,
                    [_entity.Name, !mutable ? "immutable" : "unversioned", bag.FieldName]
                );
            }

            if (hasError || bag.Table is null || bag.KeyColumns is null || bag.Columns.Count == 0)
            {
                continue;
            }

            _maps.Add(
                new ElementBagMap(
                    _maps.Count,
                    bag.Name,
                    bag.FieldName,
                    TypeDisplay.Qualified(bag.ElementType),
                    TypeDisplay.Readable(bag.ElementType),
                    PublicType(bag.ElementType),
                    bag.IsComponent,
                    new MappedTable(bag.Schema, bag.Table),
                    EquatableArray.From(bag.KeyColumns),
                    EquatableArray.From(bag.Columns),
                    bag.ExplicitTenantColumn,
                    bag.BatchSize,
                    bag.OptimisticLock,
                    SourceSpan.Of(bag.Call)
                )
            );

            if (_readsFieldUse)
            {
                _useField(
                    _entity,
                    bag.FieldName,
                    _model
                        .Compilation.GetTypeByMetadataName(CollectionFieldType.MetadataName)
                        ?.Construct(bag.ElementType)
                );

                foreach (var leaf in bag.LeafFields)
                {
                    _useStructField(leaf);
                }
            }
        }
    }

    /// <summary>
    /// Validates cross-entity table collisions (<c>TORP0192</c> and <c>TORP0026</c>) across every
    /// resolved mapping in the compilation.
    /// </summary>
    public static EquatableArray<MappingResult> ValidateTables(
        EquatableArray<MappingResult> results
    )
    {
        var entityTables = new List<(string Schema, string Name, string Display, string OwnerId)>();
        var allBags = new List<(int ResultIndex, ElementBagMap Bag, string OwnerId)>();

        for (var i = 0; i < results.Count; i++)
        {
            if (results[i].Map is not { } map)
            {
                continue;
            }

            entityTables.Add(
                (map.Table.Schema ?? "", map.Table.Name, map.Table.Display, map.EntityIdentity)
            );

            foreach (var bag in map.ElementCollections)
            {
                allBags.Add((i, bag, map.EntityIdentity));
            }
        }

        if (allBags.Count == 0)
        {
            return results;
        }

        var extra = new Dictionary<int, List<PipelineDiagnostic>>();

        void AddDiagnostic(
            int resultIndex,
            DiagnosticDescriptor descriptor,
            ElementBagMap bag,
            params string[] args
        )
        {
            if (!extra.TryGetValue(resultIndex, out var list))
            {
                extra[resultIndex] = list = [];
            }

            list.Add(PipelineDiagnostic.OfSpan(descriptor, bag.Call, EquatableArray.From(args)));
        }

        for (var i = 0; i < allBags.Count; i++)
        {
            var (resultIndex, bag, ownerId) = allBags[i];
            var (schema, name) = bag.TableKey;

            foreach (var table in entityTables)
            {
                if (table.OwnerId == ownerId)
                {
                    continue;
                }

                if (
                    string.Equals(schema, table.Schema, StringComparison.Ordinal)
                    && string.Equals(name, table.Name, StringComparison.Ordinal)
                )
                {
                    AddDiagnostic(
                        resultIndex,
                        MappingDiagnostics.ElementBagTableCollision,
                        bag,
                        bag.Table.Display,
                        bag.FieldName,
                        $"entity table '{table.Display}'"
                    );
                }
                else if (
                    string.Equals(schema, table.Schema, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(name, table.Name, StringComparison.OrdinalIgnoreCase)
                )
                {
                    AddDiagnostic(
                        resultIndex,
                        MappingDiagnostics.ColumnsDifferOnlyInCase,
                        bag,
                        $"'{table.Display}', '{bag.Table.Display}'"
                    );
                }
            }

            for (var j = i + 1; j < allBags.Count; j++)
            {
                var (otherIndex, otherBag, otherOwner) = allBags[j];

                if (otherOwner == ownerId)
                {
                    continue;
                }

                var (otherSchema, otherName) = otherBag.TableKey;

                if (
                    string.Equals(schema, otherSchema, StringComparison.Ordinal)
                    && string.Equals(name, otherName, StringComparison.Ordinal)
                )
                {
                    AddDiagnostic(
                        resultIndex,
                        MappingDiagnostics.ElementBagTableCollision,
                        bag,
                        bag.Table.Display,
                        bag.FieldName,
                        $"element collection '{otherBag.FieldName}'"
                    );

                    AddDiagnostic(
                        otherIndex,
                        MappingDiagnostics.ElementBagTableCollision,
                        otherBag,
                        otherBag.Table.Display,
                        otherBag.FieldName,
                        $"element collection '{bag.FieldName}'"
                    );
                }
                else if (
                    string.Equals(schema, otherSchema, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(name, otherName, StringComparison.OrdinalIgnoreCase)
                )
                {
                    AddDiagnostic(
                        resultIndex,
                        MappingDiagnostics.ColumnsDifferOnlyInCase,
                        bag,
                        $"'{bag.Table.Display}', '{otherBag.Table.Display}'"
                    );

                    AddDiagnostic(
                        otherIndex,
                        MappingDiagnostics.ColumnsDifferOnlyInCase,
                        otherBag,
                        $"'{bag.Table.Display}', '{otherBag.Table.Display}'"
                    );
                }
            }
        }

        if (extra.Count == 0)
        {
            return results;
        }

        var updated = new MappingResult[results.Count];

        for (var i = 0; i < results.Count; i++)
        {
            var result = results[i];

            updated[i] = extra.TryGetValue(i, out var diagnostics)
                ? result with
                {
                    Map = null,
                    Diagnostics = EquatableArray.From(result.Diagnostics.Concat(diagnostics)),
                }
                : result;
        }

        return EquatableArray.From(updated);
    }

    private string? ReadFieldName(BagCall root, ITypeSymbol elementType)
    {
        var argument = DslArgument.For(root.Call, root.Method, TorporNames.FieldParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (
            constant is not { HasValue: true, Value: string name }
            || string.IsNullOrWhiteSpace(name)
        )
        {
            _report(
                MappingDiagnostics.InvalidElementBagField,
                root.Call,
                [argument?.ToString() ?? "", TypeDisplay.Readable(elementType)]
            );

            return null;
        }

        return name;
    }

    private bool ValidateFieldOnEntity(
        InvocationExpressionSyntax call,
        string fieldName,
        ITypeSymbol elementType
    )
    {
        var members = _entity.GetMembers(fieldName);
        var field = members.OfType<IFieldSymbol>().FirstOrDefault();

        if (field is not null)
        {
            if (field.IsStatic || field.IsConst || !IsIListOf(field.Type, elementType))
            {
                _report(
                    MappingDiagnostics.InvalidElementBagField,
                    call,
                    [fieldName, TypeDisplay.Readable(elementType)]
                );

                return false;
            }

            return true;
        }

        if (members.Length > 0 || _entity.DeclaringSyntaxReferences.Length > 0)
        {
            _report(
                MappingDiagnostics.InvalidElementBagField,
                call,
                [fieldName, TypeDisplay.Readable(elementType)]
            );

            return false;
        }

        return true;
    }

    private static bool IsIListOf(ITypeSymbol fieldType, ITypeSymbol elementType) =>
        fieldType
            is INamedTypeSymbol
            {
                OriginalDefinition:
                {
                    MetadataName: "IList`1",
                    ContainingNamespace:
                    {
                        Name: "Generic",
                        ContainingNamespace:
                        {
                            Name: "Collections",
                            ContainingNamespace:
                            { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                        },
                    },
                },
                TypeArguments.Length: 1,
            } list
        && fieldType.NullableAnnotation != NullableAnnotation.Annotated
        && SymbolEqualityComparer.Default.Equals(list.TypeArguments[0], elementType)
        && list.TypeArguments[0].NullableAnnotation == elementType.NullableAnnotation;

    private static bool IsNullableElement(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
        || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);

    private bool ValidateElementType(
        InvocationExpressionSyntax call,
        string fieldName,
        ITypeSymbol elementType,
        bool isComponent
    )
    {
        var display = TypeDisplay.Readable(elementType);

        if (isComponent)
        {
            if (
                elementType is not INamedTypeSymbol { IsValueType: true, IsReadOnly: true }
                || !_isEquatableToItself(elementType)
            )
            {
                _report(
                    MappingDiagnostics.InvalidElementBagType,
                    call,
                    [
                        fieldName,
                        display,
                        "component elements must be readonly structs implementing IEquatable<T>",
                    ]
                );

                return false;
            }

            return true;
        }

        if (elementType.SpecialType == SpecialType.System_Object)
        {
            _report(
                MappingDiagnostics.InvalidElementBagType,
                call,
                [fieldName, display, "object is not allowed"]
            );

            return false;
        }

        if (elementType is IArrayTypeSymbol)
        {
            _report(
                MappingDiagnostics.InvalidElementBagType,
                call,
                [
                    fieldName,
                    display,
                    "array types such as byte[] use reference equality and are not allowed",
                ]
            );

            return false;
        }

        if (
            elementType.SpecialType == SpecialType.System_String
            || elementType.TypeKind == TypeKind.Enum
            || (elementType.IsValueType && ProviderTypes.Contains(elementType))
        )
        {
            return true;
        }

        if (elementType.IsValueType)
        {
            if (
                elementType is INamedTypeSymbol { IsReadOnly: true }
                && _isEquatableToItself(elementType)
            )
            {
                return true;
            }

            _report(
                MappingDiagnostics.InvalidElementBagType,
                call,
                [fieldName, display, "struct elements must be readonly and implement IEquatable<T>"]
            );

            return false;
        }

        if (elementType is INamedTypeSymbol { IsReferenceType: true } named)
        {
            if (!named.IsSealed)
            {
                _report(
                    MappingDiagnostics.InvalidElementBagType,
                    call,
                    [fieldName, display, "class elements must be sealed"]
                );

                return false;
            }

            if (!_isEquatableToItself(named))
            {
                _report(
                    MappingDiagnostics.InvalidElementBagType,
                    call,
                    [fieldName, display, "class elements must implement IEquatable<T>"]
                );

                return false;
            }

            if (!HasOnlyReadOnlyInstanceFields(named))
            {
                _report(
                    MappingDiagnostics.InvalidElementBagType,
                    call,
                    [fieldName, display, "all instance fields of a class element must be readonly"]
                );

                return false;
            }

            return true;
        }

        _report(
            MappingDiagnostics.InvalidElementBagType,
            call,
            [fieldName, display, "unsupported element type"]
        );

        return false;
    }

    private static bool HasOnlyReadOnlyInstanceFields(INamedTypeSymbol type)
    {
        for (
            var current = type;
            current is not null && current.SpecialType != SpecialType.System_Object;
            current = current.BaseType
        )
        {
            foreach (
                var field in current
                    .GetMembers()
                    .OfType<IFieldSymbol>()
                    .Where(field => !field.IsStatic && !field.IsConst)
            )
            {
                if (!field.IsReadOnly)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private MappedColumn? ReadElementLambda(
        BagCall elementCall,
        string fieldName,
        ITypeSymbol elementType
    )
    {
        var argument = DslArgument.For(elementCall.Call, elementCall.Method, MapParameter);

        if (DslLambda.Of(argument) is not { } lambda)
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                elementCall.Call,
                ["Element", fieldName, "expected a single-parameter lambda"]
            );

            return null;
        }

        ExpressionSyntax? body;

        if (lambda.ExpressionBody is { } expr)
        {
            body = expr;
        }
        else if (
            lambda.Block is { Statements.Count: 1 } block
            && block.Statements[0] is ExpressionStatementSyntax { Expression: { } stmt }
        )
        {
            body = stmt;
        }
        else
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                elementCall.Call,
                ["Element", fieldName, "expected a single call chain on the lambda parameter"]
            );

            return null;
        }

        var modifiers = new List<BagCall>();
        var current = body;

        while (current is InvocationExpressionSyntax call)
        {
            var method = _boundMethod(call);

            if (method is null)
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    call,
                    ["Element", fieldName, "the call could not be resolved"]
                );

                return null;
            }

            modifiers.Insert(0, new BagCall(call, method));
            current = (call.Expression as MemberAccessExpressionSyntax)?.Expression;
        }

        if (
            current is not IdentifierNameSyntax identifier
            || identifier.Identifier.ValueText != lambda.Parameter
        )
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                elementCall.Call,
                ["Element", fieldName, "the chain must start at the lambda parameter"]
            );

            return null;
        }

        var target = new FieldTarget(
            ColumnSource.Field,
            GeneratedMemberNames.Of(fieldName),
            fieldName,
            elementType
        );

        var (columnName, conversion, getter, valueIsPublic, providerIsText, failed) =
            ReadColumnModifiers(
                modifiers,
                target,
                fieldName,
                lambdaKind: "Element",
                elementCall.Call,
                requireExplicitColumn: true,
                columnError: MappingDiagnostics.InvalidElementBagColumn
            );

        if (failed)
        {
            return null;
        }

        if (columnName is null)
        {
            _report(
                MappingDiagnostics.InvalidElementBagColumn,
                elementCall.Call,
                [fieldName, "explicit .Column(\"...\") is required"]
            );

            return null;
        }

        return BuildColumn(target, columnName, conversion, getter, valueIsPublic, providerIsText);
    }

    private List<MappedColumn>? ReadComponentLambda(
        BagCall componentCall,
        string fieldName,
        string ownerName,
        INamedTypeSymbol component,
        List<IFieldSymbol> leafFields
    )
    {
        var argument = DslArgument.For(componentCall.Call, componentCall.Method, MapParameter);

        if (DslLambda.Of(argument) is not { } lambda)
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                componentCall.Call,
                ["Component", fieldName, "expected a single-parameter lambda"]
            );

            return null;
        }

        var expressions = new List<ExpressionSyntax>();

        if (lambda.ExpressionBody is { } expr)
        {
            expressions.Add(expr);
        }
        else if (lambda.Block is { } block)
        {
            foreach (var statement in block.Statements)
            {
                if (
                    statement is ExpressionStatementSyntax
                    {
                        Expression: InvocationExpressionSyntax call
                    }
                )
                {
                    expressions.Add(call);
                }
                else
                {
                    _report(
                        MappingDiagnostics.UnreadableElementBagLambda,
                        statement,
                        ["Component", fieldName, "expected only mapping call statements"]
                    );

                    return null;
                }
            }
        }
        else
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                componentCall.Call,
                ["Component", fieldName, "lambda body is missing"]
            );

            return null;
        }

        var fields = new ComponentFields(component);
        var columns = new List<MappedColumn>();
        var anyError = false;

        foreach (var expression in expressions)
        {
            var chain = new List<BagCall>();
            var current = expression;
            var ok = true;

            while (current is InvocationExpressionSyntax call)
            {
                var method = _boundMethod(call);

                if (method is null)
                {
                    _report(
                        MappingDiagnostics.UnreadableElementBagLambda,
                        call,
                        ["Component", fieldName, "the call could not be resolved"]
                    );

                    ok = false;
                    anyError = true;

                    break;
                }

                chain.Insert(0, new BagCall(call, method));
                current = (call.Expression as MemberAccessExpressionSyntax)?.Expression;
            }

            if (!ok || chain.Count == 0)
            {
                continue;
            }

            if (
                current is not IdentifierNameSyntax identifier
                || identifier.Identifier.ValueText != lambda.Parameter
            )
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    expression,
                    ["Component", fieldName, "each statement must start at the lambda parameter"]
                );

                anyError = true;

                continue;
            }

            var root = chain[0];
            var modifiers = chain.Skip(1).ToList();

            if (root.Method.Name is not (TorporNames.Field or TorporNames.Property))
            {
                _report(
                    MappingDiagnostics.DisallowedElementBagModifier,
                    root.Call,
                    [
                        fieldName,
                        root.Method.Name,
                        "only Field and Property leaves are allowed inside Component",
                    ]
                );

                anyError = true;

                continue;
            }

            var target = ResolveComponentTarget(root, component, fields);

            if (target is not ({ } resolvedTarget, { } leafField))
            {
                anyError = true;

                continue;
            }

            _requireVisible(resolvedTarget.FieldType, root.Call);

            if (
                resolvedTarget.FieldType.IsReferenceType
                && resolvedTarget.FieldType.NullableAnnotation == NullableAnnotation.None
            )
            {
                _report(
                    MappingDiagnostics.ObliviousNullability,
                    root.Call,
                    [resolvedTarget.Description, TypeDisplay.Readable(resolvedTarget.FieldType)]
                );

                anyError = true;

                continue;
            }

            var accessorName = ownerName + resolvedTarget.Name;

            if (!_memberNames.Accepts(accessorName))
            {
                _report(
                    MappingDiagnostics.InvalidMemberName,
                    root.Call,
                    [accessorName, $"{fieldName}.{resolvedTarget.FieldName}"]
                );

                anyError = true;

                continue;
            }

            var (columnName, conversion, getter, valueIsPublic, providerIsText, failed) =
                ReadColumnModifiers(
                    modifiers,
                    resolvedTarget,
                    fieldName,
                    lambdaKind: "Component",
                    root.Call,
                    requireExplicitColumn: false,
                    columnError: MappingDiagnostics.InvalidElementComponent
                );

            if (failed)
            {
                anyError = true;

                continue;
            }

            var finalColumn = columnName ?? ColumnNaming.ColumnName(resolvedTarget.Name);

            columns.Add(
                BuildColumn(
                    resolvedTarget,
                    finalColumn,
                    conversion,
                    getter,
                    valueIsPublic,
                    providerIsText
                )
            );

            leafFields.Add(leafField);
        }

        if (anyError)
        {
            return null;
        }

        if (columns.Count == 0)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                componentCall.Call,
                [fieldName, "component element maps no column"]
            );

            return null;
        }

        var unmapped = fields.NotIn(columns.Select(c => c.FieldName)).ToList();

        if (unmapped.Count > 0)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                componentCall.Call,
                [fieldName, $"unmapped instance field(s): {string.Join(", ", unmapped)}"]
            );

            return null;
        }

        if (columns.All(c => c.NullHandling == NullHandling.ReadAsNull))
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                componentCall.Call,
                [fieldName, "at least one component leaf must be non-nullable"]
            );

            return null;
        }

        var duplicateCols = columns
            .GroupBy(c => c.ColumnName, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in duplicateCols)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                componentCall.Call,
                [fieldName, $"duplicate leaf column '{group.Key}'"]
            );

            anyError = true;
        }

        if (
            ReportCaseOnlyDuplicates(componentCall.Call, columns.Select(c => c.ColumnName).ToList())
        )
        {
            anyError = true;
        }

        return anyError ? null : columns;
    }

    private (
        string? ColumnName,
        ColumnConversion? Conversion,
        TypedGetter? Getter,
        bool? ValueIsPublic,
        bool? ProviderIsText,
        bool Failed
    ) ReadColumnModifiers(
        IReadOnlyList<BagCall> modifiers,
        FieldTarget target,
        string fieldName,
        string lambdaKind,
        SyntaxNode at,
        bool requireExplicitColumn,
        DiagnosticDescriptor columnError
    )
    {
        string? columnName = null;
        var columnDeclared = false;
        ColumnConversion? conversion = null;
        TypedGetter? getter = null;
        bool? valueIsPublic = null;
        bool? providerIsText = null;
        string? storageMethod = null;
        var failed = false;

        foreach (var modifier in modifiers)
        {
            var name = modifier.Method.Name;

            if (name == JsonbStorageReader.AsJsonb)
            {
                if (lambdaKind == "Component")
                {
                    _report(
                        MappingDiagnostics.UnsupportedJsonbStorage,
                        modifier.Call,
                        [
                            target.Description,
                            "a component field cannot be stored as jsonb; map the component as jsonb instead",
                        ]
                    );
                }
                else
                {
                    _report(
                        MappingDiagnostics.DisallowedElementBagModifier,
                        modifier.Call,
                        [fieldName, name, "scalar element collections cannot be stored as jsonb"]
                    );
                }

                failed = true;

                continue;
            }

            if (DisallowedModifiers.Contains(name))
            {
                _report(
                    MappingDiagnostics.DisallowedElementBagModifier,
                    modifier.Call,
                    [fieldName, name, $"'{name}' is not allowed inside .{lambdaKind}(...)"]
                );

                failed = true;

                continue;
            }

            switch (name)
            {
                case TorporNames.Column:
                    if (columnDeclared)
                    {
                        _report(
                            columnError,
                            modifier.Call,
                            [fieldName, ".Column(...) may be called at most once"]
                        );

                        failed = true;

                        break;
                    }

                    columnDeclared = true;

                    var arg = DslArgument.For(
                        modifier.Call,
                        modifier.Method,
                        TorporNames.NameParameter
                    );

                    var constant = arg is null
                        ? default
                        : _model.GetConstantValue(arg, _cancellation);

                    if (constant is not { HasValue: true, Value: string col })
                    {
                        _report(
                            MappingDiagnostics.UnreadableElementBagLambda,
                            modifier.Call,
                            [
                                lambdaKind,
                                fieldName,
                                ".Column(...) requires a compile-time constant string",
                            ]
                        );

                        failed = true;
                    }
                    else if (string.IsNullOrWhiteSpace(col))
                    {
                        _report(
                            columnError,
                            modifier.Call,
                            [fieldName, ".Column(...) must not be empty or whitespace"]
                        );

                        failed = true;
                    }
                    else
                    {
                        columnName = col;
                    }

                    break;

                case TorporNames.ConvertedBy:
                    if (storageMethod is not null || conversion is not null)
                    {
                        _report(
                            columnError,
                            modifier.Call,
                            [fieldName, "storage or converter is declared more than once"]
                        );

                        failed = true;

                        break;
                    }

                    storageMethod = name;
                    var parsed = ReadConvertedBy(modifier, target);

                    if (parsed is null)
                    {
                        failed = true;
                    }
                    else
                    {
                        (conversion, getter, valueIsPublic, providerIsText) = parsed.Value;
                    }

                    break;

                case EnumStorageReader.AsInteger:
                case EnumStorageReader.AsString:
                case EnumStorageReader.AsNativeEnum:
                    if (storageMethod is not null || conversion is not null)
                    {
                        _report(
                            columnError,
                            modifier.Call,
                            [fieldName, "storage or converter is declared more than once"]
                        );

                        failed = true;

                        break;
                    }

                    if (EnumStorageReader.EnumOf(target.FieldType) is not { } enumType)
                    {
                        _report(
                            columnError,
                            modifier.Call,
                            [fieldName, $"'{name}' can only be used on enum elements"]
                        );

                        failed = true;

                        break;
                    }

                    storageMethod = name;
                    var enumConversion = _enums.Read(modifier.Call, modifier.Method, enumType);

                    if (enumConversion is null)
                    {
                        failed = true;
                    }
                    else
                    {
                        conversion = enumConversion;
                        getter = EnumGetter(enumConversion.Provider);
                        valueIsPublic = PublicType(enumType);
                        providerIsText = false;
                    }

                    break;

                default:
                    _report(
                        MappingDiagnostics.DisallowedElementBagModifier,
                        modifier.Call,
                        [fieldName, name, $"'{name}' is not allowed inside .{lambdaKind}(...)"]
                    );

                    failed = true;

                    break;
            }
        }

        if (
            !failed
            && conversion is null
            && storageMethod is null
            && EnumStorageReader.EnumOf(target.FieldType) is { } defaultEnum
        )
        {
            var enumConversion = _enums.Default(defaultEnum, at);

            if (enumConversion is null)
            {
                failed = true;
            }
            else
            {
                conversion = enumConversion;
                getter = EnumGetter(enumConversion.Provider);
                valueIsPublic = PublicType(defaultEnum);
                providerIsText = false;
            }
        }

        if (requireExplicitColumn && !columnDeclared)
        {
            _report(columnError, at, [fieldName, "explicit .Column(\"...\") is required"]);

            failed = true;
        }

        return (columnName, conversion, getter, valueIsPublic, providerIsText, failed);
    }

    private (
        ColumnConversion Conversion,
        TypedGetter Getter,
        bool ValueIsPublic,
        bool ProviderIsText
    )? ReadConvertedBy(BagCall convertedBy, FieldTarget target)
    {
        var typeArgs = convertedBy.Method.TypeArguments;

        ITypeSymbol converter;
        ITypeSymbol domain;
        ITypeSymbol provider;

        if (TorporNames.IsNullableColumnConversion(convertedBy.Method.ContainingType))
        {
            if (typeArgs.Length != 3)
            {
                return null;
            }

            converter = typeArgs[0];
            domain = typeArgs[1];
            provider = typeArgs[2];
        }
        else
        {
            if (typeArgs.Length != 2)
            {
                return null;
            }

            converter = typeArgs[0];
            provider = typeArgs[1];
            domain = converter
                .AllInterfaces.FirstOrDefault(@interface =>
                    TorporNames.IsValueConverter(@interface)
                    && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[1], provider)
                )
                ?.TypeArguments[0]
                ?? target.FieldType;

            if (
                target.FieldType is INamedTypeSymbol
                {
                    OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
                } nullable
            )
            {
                _report(
                    MappingDiagnostics.NullableConverterField,
                    convertedBy.Call,
                    [target.Description, TypeDisplay.Readable(nullable.TypeArguments[0])]
                );

                return null;
            }
        }

        _requireVisible(converter, convertedBy.Call);
        _requireVisible(provider, convertedBy.Call);

        if (
            provider is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullableProvider
        )
        {
            _report(
                MappingDiagnostics.NullableProviderType,
                convertedBy.Call,
                [
                    TypeDisplay.Readable(converter),
                    TypeDisplay.Readable(provider),
                    TypeDisplay.Readable(nullableProvider.TypeArguments[0]),
                ]
            );

            return null;
        }

        var registration =
            ProviderTypes.Contains(domain)
            || domain.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                ? DomainRegistration.None
            : domain.IsValueType ? DomainRegistration.Struct
            : DomainRegistration.Class;

        var conversion = new ConverterConversion(
            TypeDisplay.Qualified(converter),
            TypeDisplay.Qualified(domain),
            TypeDisplay.Qualified(provider),
            registration
        );

        return (
            conversion,
            TypedGetters.Of(provider),
            PublicType(domain),
            provider.SpecialType == SpecialType.System_String
        );
    }

    private (FieldTarget Target, IFieldSymbol Field)? ResolveComponentTarget(
        BagCall root,
        INamedTypeSymbol component,
        ComponentFields fields
    )
    {
        FieldTarget? target = null;

        if (root.Method.Name == TorporNames.Field)
        {
            var arg = DslArgument.For(root.Call, root.Method, TorporNames.FieldParameter);
            var constant = arg is null ? default : _model.GetConstantValue(arg, _cancellation);

            if (
                constant is not { HasValue: true, Value: string name }
                || string.IsNullOrWhiteSpace(name)
            )
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    root.Call,
                    ["Component", component.Name, "Field(...) requires a non-empty constant name"]
                );

                return null;
            }

            target = new FieldTarget(
                ColumnSource.Field,
                GeneratedMemberNames.Of(name),
                name,
                root.Method.TypeArguments[0]
            );
        }
        else if (root.Method.Name == TorporNames.Property)
        {
            var arg = DslArgument.For(root.Call, root.Method, TorporNames.PropertyParameter);

            if (
                DslLambda.Of(arg)
                    is {
                        ExpressionBody: MemberAccessExpressionSyntax
                        {
                            Expression: IdentifierNameSyntax identifier
                        } access,
                    } lambda
                && identifier.Identifier.ValueText == lambda.Parameter
                && _model.GetSymbolInfo(access, _cancellation).Symbol is IPropertySymbol property
                && SymbolEqualityComparer.Default.Equals(property.ContainingType, component)
            )
            {
                target = new FieldTarget(
                    ColumnSource.Property,
                    GeneratedMemberNames.Of(property.Name),
                    BackingFields.BackingField(property.Name),
                    property.Type
                );
            }
            else
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    root.Call,
                    [
                        "Component",
                        component.Name,
                        "Property(...) requires a direct auto-property selector",
                    ]
                );

                return null;
            }
        }

        if (target is null)
        {
            return null;
        }

        var field = fields.Find(target.FieldName, target.FieldType);

        if (field is not null && ComponentFields.NullabilityAgrees(field.Type, target.FieldType))
        {
            var typed =
                field.Type.NullableAnnotation == NullableAnnotation.None
                    ? target
                    : target with
                    {
                        FieldType = field.Type,
                    };

            return (typed, field);
        }

        _report(
            MappingDiagnostics.ComponentFieldMismatch,
            root.Call,
            [
                TypeDisplay.Readable(component),
                target.Description,
                TypeDisplay.Readable(target.FieldType),
                field is null
                    ? ""
                    : $"; the field is declared '{TypeDisplay.Readable(field.Type)}' and nullability must match",
            ]
        );

        return null;
    }

    private string? ReadTableOrSchemaName(BagCall modifier, string fieldName, string kind)
    {
        var argument = DslArgument.For(modifier.Call, modifier.Method, TorporNames.NameParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (
            constant is not { HasValue: true, Value: string name }
            || string.IsNullOrWhiteSpace(name)
        )
        {
            _report(
                MappingDiagnostics.InvalidElementBagTable,
                modifier.Call,
                [fieldName, $"{kind} must be a non-empty compile-time constant string"]
            );

            return null;
        }

        return name;
    }

    private string? ReadTenantColumnName(BagCall modifier, string fieldName)
    {
        var argument = DslArgument.For(modifier.Call, modifier.Method, TorporNames.NameParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (
            constant is not { HasValue: true, Value: string name }
            || string.IsNullOrWhiteSpace(name)
        )
        {
            _report(
                MappingDiagnostics.InvalidElementBagTenantColumn,
                modifier.Call,
                [fieldName, "must be a non-empty compile-time constant string"]
            );

            return null;
        }

        return name;
    }

    private int? ReadBatchSize(BagCall modifier, string fieldName)
    {
        var argument = DslArgument.For(modifier.Call, modifier.Method, TorporNames.SizeParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is { HasValue: true, Value: int size and >= 1 })
        {
            return size;
        }

        _report(MappingDiagnostics.BatchSizeNotConstant, modifier.Call, [fieldName]);

        return null;
    }

    private bool? ReadOptimisticLock(BagCall modifier, string fieldName)
    {
        var argument = DslArgument.For(
            modifier.Call,
            modifier.Method,
            TorporNames.EnabledParameter
        );

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is { HasValue: true, Value: bool enabled })
        {
            return enabled;
        }

        _report(MappingDiagnostics.CollectionOptimisticLockNotConstant, modifier.Call, [fieldName]);

        return null;
    }

    private bool ReportCaseOnlyDuplicates(SyntaxNode at, IReadOnlyList<string> names)
    {
        var reported = false;

        foreach (
            var group in names
                .Distinct(StringComparer.Ordinal)
                .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
                .Where(group => group.Count() > 1)
        )
        {
            _report(
                MappingDiagnostics.ColumnsDifferOnlyInCase,
                at,
                [string.Join(", ", group.Select(name => $"'{name}'"))]
            );

            reported = true;
        }

        return reported;
    }

    private static MappedColumn BuildColumn(
        FieldTarget target,
        string columnName,
        ColumnConversion? conversion,
        TypedGetter? getter,
        bool? valueIsPublic,
        bool? providerIsText
    )
    {
        var valueType = ColumnValueType.Of(target.FieldType);
        var readType =
            target.FieldType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                ? ((INamedTypeSymbol)target.FieldType).TypeArguments[0]
                : target.FieldType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        return new MappedColumn(
            target.Source,
            target.Name,
            target.FieldName,
            valueType.FieldType,
            TypeDisplay.Readable(target.FieldType),
            valueType.ReadType,
            valueType.NullHandling,
            columnName,
            conversion,
            getter ?? valueType.ReadGetter,
            valueIsPublic ?? PublicType(readType),
            providerIsText ?? readType.SpecialType == SpecialType.System_String
        );
    }

    private static TypedGetter EnumGetter(string provider) =>
        provider switch
        {
            "short" => TypedGetter.Int16,
            "int" => TypedGetter.Int32,
            "long" => TypedGetter.Int64,
            _ => TypedGetter.String,
        };

    private static bool PublicType(ITypeSymbol type) =>
        type switch
        {
            IArrayTypeSymbol array => PublicType(array.ElementType),
            INamedTypeSymbol named => named.DeclaredAccessibility == Accessibility.Public
                && (named.ContainingType is null || PublicType(named.ContainingType))
                && named.TypeArguments.All(PublicType),
            _ => false,
        };

    internal readonly record struct BagCall(InvocationExpressionSyntax Call, IMethodSymbol Method);

    private sealed record FieldTarget(
        ColumnSource Source,
        string Name,
        string FieldName,
        ITypeSymbol FieldType
    )
    {
        public string Description =>
            Source == ColumnSource.Property
                ? $"auto-property {Name} ({TypeDisplay.Readable(FieldType)})"
                : $"field {FieldName} ({TypeDisplay.Readable(FieldType)})";
    }

    private sealed record PendingBag(
        InvocationExpressionSyntax Call,
        string Name,
        string FieldName,
        ITypeSymbol ElementType,
        bool IsComponent,
        string? Schema,
        string? Table,
        List<string>? KeyColumns,
        string? ExplicitTenantColumn,
        bool TenantDeclared,
        int BatchSize,
        bool OptimisticLock,
        bool ExplicitOptimisticLockTrue,
        List<MappedColumn> Columns,
        List<IFieldSymbol> LeafFields,
        bool HasError
    );
}
