using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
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
/// <see cref="ElementTableResolver.Validate"/> once all mappings in the compilation are known.
/// </summary>
internal sealed class ElementBagReader
{
    private const string MapParameter = "map";

    private static readonly ImmutableHashSet<string> DisallowedModifiers = ImmutableHashSet.Create(
        StringComparer.Ordinal,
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

        var hasError = !ValidateFieldOnEntity(root.Call, fieldName, elementType);
        var (nullableElement, nullabilityError) = CheckElementNullability(
            root.Call,
            fieldName,
            elementType
        );

        if (nullabilityError)
        {
            hasError = true;
        }

        _requireVisible(elementType, root.Call);

        var parsed = ReadBagModifiers(root, fieldName, modifiers);

        if (parsed.HasError)
        {
            hasError = true;
        }

        var isComponent = parsed.ComponentCall is not null;
        var hasValidShape = (parsed.ElementCall is null) != (parsed.ComponentCall is null);

        if (!hasValidShape)
        {
            _report(MappingDiagnostics.ElementBagShapeConflict, root.Call, [fieldName]);

            hasError = true;
        }

        var elementTypeValid =
            hasValidShape
            && !nullableElement
            && ValidateElementType(root.Call, fieldName, elementType, isComponent);

        if (hasValidShape && !nullableElement && !elementTypeValid)
        {
            hasError = true;
        }

        var (columns, leafFields, columnsFailed) = ReadBagColumns(
            parsed,
            fieldName,
            name,
            elementType,
            elementTypeValid
        );

        if (columnsFailed)
        {
            hasError = true;
        }

        _pending.Add(
            new PendingBag(
                root.Call,
                name,
                fieldName,
                elementType,
                isComponent,
                parsed.Schema,
                parsed.Table,
                parsed.KeyColumns,
                parsed.ExplicitTenantColumn,
                parsed.TenantDeclared,
                parsed.BatchSize,
                parsed.OptimisticLock,
                parsed.ExplicitOptimisticLockTrue,
                columns,
                leafFields,
                hasError
            )
        );
    }

    /// <summary>Checks the bags of a flat mapping or a hierarchy root, which owns its key.</summary>
    public void Validate(
        ClassDeclarationSyntax declaration,
        MappedTable? entityTable,
        int idLeafCount,
        MemberMap? ownerTenant,
        MemberMap? version,
        bool mutable,
        IReadOnlyList<MemberMap> members,
        IReadOnlyList<CollectionMap> collections
    ) =>
        Validate(
            declaration,
            entityTable,
            new ElementBagOwner(
                _entity.Name,
                TypeDisplay.Readable(_entity),
                idLeafCount,
                ownerTenant?.Columns[0].ColumnName,
                version is not null,
                mutable
            ),
            members,
            collections
        );

    /// <summary>
    /// Checks the bags of a subclass mapping by what the mapping itself says; what they need of the
    /// root is checked once the hierarchy is resolved (<see cref="ElementBagOwnerRules"/>).
    /// </summary>
    public void ValidateDeclared(
        ClassDeclarationSyntax declaration,
        IReadOnlyList<MemberMap> members,
        IReadOnlyList<CollectionMap> collections
    ) => Validate(declaration, entityTable: null, owner: null, members, collections);

    private void Validate(
        ClassDeclarationSyntax declaration,
        MappedTable? entityTable,
        ElementBagOwner? owner,
        IReadOnlyList<MemberMap> members,
        IReadOnlyList<CollectionMap> collections
    )
    {
        if (_pending.Count == 0)
        {
            return;
        }

        var seenTables = new List<(MappedTable Table, string Label)>();

        if (entityTable is not null)
        {
            seenTables.Add((entityTable, $"entity table '{entityTable.Display}'"));
        }

        var takenAccessors = CollectTakenAccessors(members, collections);

        foreach (var bag in _pending)
        {
            ValidateBag(bag, declaration, owner, seenTables, takenAccessors);
        }
    }

    private (bool IsNullable, bool HasError) CheckElementNullability(
        InvocationExpressionSyntax call,
        string fieldName,
        ITypeSymbol elementType
    )
    {
        if (IsNullableElement(elementType))
        {
            _report(
                MappingDiagnostics.NullableElementBagType,
                call,
                [fieldName, TypeDisplay.Readable(elementType)]
            );

            return (true, true);
        }

        if (
            elementType.IsReferenceType
            && elementType.NullableAnnotation == NullableAnnotation.None
        )
        {
            _report(
                MappingDiagnostics.ObliviousNullability,
                call,
                [$"element collection '{fieldName}'", TypeDisplay.Readable(elementType)]
            );

            return (false, true);
        }

        return (false, false);
    }

    private BagModifierState ReadBagModifiers(
        BagCall root,
        string fieldName,
        IReadOnlyList<BagCall> modifiers
    )
    {
        var state = new BagModifierState();

        foreach (var modifier in modifiers)
        {
            ApplyBagModifier(state, fieldName, modifier);
        }

        if (!state.TableDeclared)
        {
            _report(
                MappingDiagnostics.InvalidElementBagTable,
                root.Call,
                [fieldName, "missing required .Table(...) call"]
            );

            state.HasError = true;
        }

        if (!state.KeyDeclared)
        {
            _report(MappingDiagnostics.ElementBagWithoutKey, root.Call, [fieldName]);

            state.HasError = true;
        }

        return state;
    }

    private void ApplyBagModifier(BagModifierState state, string fieldName, BagCall modifier)
    {
        switch (modifier.Method.Name)
        {
            case TorporNames.Schema:
                if (state.SchemaDeclared)
                {
                    _report(MappingDiagnostics.MultipleSchemas, modifier.Call, []);

                    state.HasError = true;
                }
                else
                {
                    state.SchemaDeclared = true;
                    state.Schema = ReadTableOrSchemaName(modifier, fieldName, "schema");

                    if (state.Schema is null)
                    {
                        state.HasError = true;
                    }
                }

                break;

            case TorporNames.Table:
                if (state.TableDeclared)
                {
                    _report(
                        MappingDiagnostics.InvalidElementBagTable,
                        modifier.Call,
                        [fieldName, ".Table(...) may be called at most once"]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.TableDeclared = true;
                    state.Table = ReadTableOrSchemaName(modifier, fieldName, "table");

                    if (state.Table is null)
                    {
                        state.HasError = true;
                    }
                }

                break;

            case TorporNames.Key:
                if (state.KeyDeclared)
                {
                    _report(MappingDiagnostics.RepeatedSetting, modifier.Call, [TorporNames.Key]);

                    state.HasError = true;
                }
                else
                {
                    state.KeyDeclared = true;
                    state.KeyColumns = _columnNamesOf(modifier.Call, modifier.Method);

                    if (state.KeyColumns is null)
                    {
                        state.HasError = true;
                    }
                }

                break;

            case TorporNames.TenantColumn:
                if (state.TenantDeclared)
                {
                    _report(
                        MappingDiagnostics.RepeatedSetting,
                        modifier.Call,
                        [TorporNames.TenantColumn]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.TenantDeclared = true;
                    state.ExplicitTenantColumn = ReadTenantColumnName(modifier, fieldName);

                    if (state.ExplicitTenantColumn is null)
                    {
                        state.HasError = true;
                    }
                }

                break;

            case TorporNames.BatchSize:
                if (state.BatchSizeDeclared)
                {
                    _report(
                        MappingDiagnostics.RepeatedSetting,
                        modifier.Call,
                        [TorporNames.BatchSize]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.BatchSizeDeclared = true;
                    var parsed = ReadBatchSize(modifier, fieldName);

                    if (parsed is null)
                    {
                        state.HasError = true;
                    }
                    else
                    {
                        state.BatchSize = parsed.Value;
                    }
                }

                break;

            case TorporNames.OptimisticLock:
                if (state.OptimisticLockDeclared)
                {
                    _report(
                        MappingDiagnostics.RepeatedSetting,
                        modifier.Call,
                        [TorporNames.OptimisticLock]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.OptimisticLockDeclared = true;
                    var parsed = ReadOptimisticLock(modifier, fieldName);

                    if (parsed is null)
                    {
                        state.HasError = true;
                    }
                    else
                    {
                        state.OptimisticLock = parsed.Value;
                        state.ExplicitOptimisticLockTrue = parsed.Value;
                    }
                }

                break;

            case TorporNames.Element:
                if (state.ElementCall is not null)
                {
                    _report(
                        MappingDiagnostics.RepeatedSetting,
                        modifier.Call,
                        [TorporNames.Element]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.ElementCall = modifier;
                }

                break;

            case TorporNames.Component:
                if (state.ComponentCall is not null)
                {
                    _report(
                        MappingDiagnostics.RepeatedSetting,
                        modifier.Call,
                        [TorporNames.Component]
                    );

                    state.HasError = true;
                }
                else
                {
                    state.ComponentCall = modifier;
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

                state.HasError = true;

                break;
        }
    }

    private (List<MappedColumn> Columns, List<IFieldSymbol> LeafFields, bool Failed) ReadBagColumns(
        BagModifierState parsed,
        string fieldName,
        string ownerName,
        ITypeSymbol elementType,
        bool elementTypeValid
    )
    {
        var columns = new List<MappedColumn>();
        var leafFields = new List<IFieldSymbol>();

        if (!elementTypeValid)
        {
            return (columns, leafFields, false);
        }

        if (parsed.ElementCall is { } elem && parsed.ComponentCall is null)
        {
            if (ReadElementLambda(elem, fieldName, elementType) is { } column)
            {
                columns.Add(column);

                return (columns, leafFields, false);
            }

            return (columns, leafFields, true);
        }

        if (parsed.ComponentCall is { } comp && parsed.ElementCall is null)
        {
            if (
                elementType is INamedTypeSymbol { IsValueType: true } component
                && ReadComponentLambda(comp, fieldName, ownerName, component, leafFields)
                    is { } componentColumns
            )
            {
                columns.AddRange(componentColumns);

                return (columns, leafFields, false);
            }

            return (columns, leafFields, true);
        }

        return (columns, leafFields, false);
    }

    private void ValidateBag(
        PendingBag bag,
        ClassDeclarationSyntax declaration,
        ElementBagOwner? owner,
        List<(MappedTable Table, string Label)> seenTables,
        Dictionary<string, string> takenAccessors
    )
    {
        var hasError = bag.HasError;

        if (ValidateKeyColumns(bag, owner))
        {
            hasError = true;
        }

        var (effectiveTenant, tenantError) = ValidateTenantColumn(bag, owner);

        if (tenantError)
        {
            hasError = true;
        }

        if (ValidateColumnCollisions(bag, effectiveTenant))
        {
            hasError = true;
        }

        if (ValidateTableUniqueness(bag, seenTables))
        {
            hasError = true;
        }

        if (ValidateAccessors(bag, declaration, takenAccessors))
        {
            hasError = true;
        }

        if (owner is not null)
        {
            ElementBagOwnerRules.ReportIneffectiveLock(
                owner,
                bag.FieldName,
                bag.ExplicitOptimisticLockTrue,
                ReportAt(bag)
            );
        }

        if (hasError || bag.Table is null || bag.KeyColumns is null || bag.Columns.Count == 0)
        {
            return;
        }

        _maps.Add(
            new ElementBagMap(
                _maps.Count,
                bag.Name,
                bag.FieldName,
                TypeDisplay.Qualified(bag.ElementType),
                TypeDisplay.Readable(bag.ElementType),
                ColumnConversionRules.IsPublicType(bag.ElementType),
                bag.IsComponent,
                new MappedTable(bag.Schema, bag.Table),
                EquatableArray.From(bag.KeyColumns),
                EquatableArray.From(bag.Columns),
                bag.ExplicitTenantColumn,
                bag.BatchSize,
                bag.OptimisticLock,
                SourceSpan.Of(bag.Call),
                ProviderTypes.Contains(bag.ElementType),
                bag.TenantDeclared,
                bag.ExplicitOptimisticLockTrue
            )
        );

        RecordFieldUse(bag);
    }

    private Action<DiagnosticDescriptor, string[]> ReportAt(PendingBag bag) =>
        (descriptor, arguments) => _report(descriptor, bag.Call, arguments);

    private bool ValidateKeyColumns(PendingBag bag, ElementBagOwner? owner)
    {
        if (bag.KeyColumns is not { } keys)
        {
            return false;
        }

        var hasError = false;

        if (
            owner is not null
            && !ElementBagOwnerRules.ValidateKeyColumnCount(
                owner,
                bag.FieldName,
                keys.Count,
                ReportAt(bag)
            )
        )
        {
            hasError = true;
        }

        if (ReportCaseOnlyDuplicates(bag.Call, keys))
        {
            hasError = true;
        }

        return hasError;
    }

    private (string? EffectiveTenant, bool HasError) ValidateTenantColumn(
        PendingBag bag,
        ElementBagOwner? owner
    )
    {
        var hasError =
            owner is not null
            && !ElementBagOwnerRules.ValidateDeclaredTenant(
                owner,
                bag.FieldName,
                bag.TenantDeclared,
                ReportAt(bag)
            );

        var effectiveTenant = bag.TenantDeclared ? bag.ExplicitTenantColumn : owner?.TenantColumn;

        if (effectiveTenant is null || bag.KeyColumns is not { } tenantKeys)
        {
            return (effectiveTenant, hasError);
        }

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
            else if (string.Equals(key, effectiveTenant, StringComparison.OrdinalIgnoreCase))
            {
                _report(
                    MappingDiagnostics.ColumnsDifferOnlyInCase,
                    bag.Call,
                    [$"'{key}', '{effectiveTenant}'"]
                );

                hasError = true;
            }
        }

        return (effectiveTenant, hasError);
    }

    private bool ValidateColumnCollisions(PendingBag bag, string? effectiveTenant)
    {
        if (bag.Columns.Count == 0)
        {
            return false;
        }

        var hasError = false;
        var diagnostic = bag.IsComponent
            ? MappingDiagnostics.InvalidElementComponent
            : MappingDiagnostics.InvalidElementBagColumn;

        foreach (var column in bag.Columns)
        {
            if (bag.KeyColumns is { } colKeys)
            {
                foreach (var key in colKeys)
                {
                    if (ReportColumnCollision(bag, diagnostic, key, column.ColumnName, "key"))
                    {
                        hasError = true;
                    }
                }
            }

            if (
                effectiveTenant is not null
                && ReportColumnCollision(
                    bag,
                    diagnostic,
                    effectiveTenant,
                    column.ColumnName,
                    "tenant"
                )
            )
            {
                hasError = true;
            }
        }

        return hasError;
    }

    private bool ReportColumnCollision(
        PendingBag bag,
        DiagnosticDescriptor diagnostic,
        string otherColumn,
        string elementColumn,
        string otherKind
    )
    {
        if (string.Equals(otherColumn, elementColumn, StringComparison.Ordinal))
        {
            _report(
                diagnostic,
                bag.Call,
                [
                    bag.FieldName,
                    $"column '{elementColumn}' collides with {otherKind} column '{otherColumn}'",
                ]
            );

            return true;
        }

        if (string.Equals(otherColumn, elementColumn, StringComparison.OrdinalIgnoreCase))
        {
            _report(
                MappingDiagnostics.ColumnsDifferOnlyInCase,
                bag.Call,
                [$"'{otherColumn}', '{elementColumn}'"]
            );

            return true;
        }

        return false;
    }

    private bool ValidateTableUniqueness(
        PendingBag bag,
        List<(MappedTable Table, string Label)> seenTables
    )
    {
        if (bag.Table is not { } tableName)
        {
            return false;
        }

        var hasError = false;
        var mappedTable = new MappedTable(bag.Schema, tableName);

        foreach (var (other, label) in seenTables)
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
                ) && string.Equals(other.Name, mappedTable.Name, StringComparison.OrdinalIgnoreCase)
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

        seenTables.Add((mappedTable, $"element collection '{bag.FieldName}'"));

        return hasError;
    }

    private bool ValidateAccessors(
        PendingBag bag,
        ClassDeclarationSyntax declaration,
        Dictionary<string, string> takenAccessors
    )
    {
        var hasError = false;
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

        return hasError;
    }

    private void RecordFieldUse(PendingBag bag)
    {
        if (!_readsFieldUse)
        {
            return;
        }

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

        if (IsDirectScalarElement(elementType))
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
                [
                    LambdaName(ElementLambdaKind.Element),
                    fieldName,
                    "expected a single-parameter lambda",
                ]
            );

            return null;
        }

        var body = SingleChainBody(lambda);

        if (body is null)
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                elementCall.Call,
                [
                    LambdaName(ElementLambdaKind.Element),
                    fieldName,
                    "expected a single call chain on the lambda parameter",
                ]
            );

            return null;
        }

        var modifiers = ReadCallChain(body, lambda.Parameter, fieldName, ElementLambdaKind.Element);

        if (modifiers is null)
        {
            return null;
        }

        var target = new FieldTarget(
            ColumnSource.Field,
            GeneratedMemberNames.Of(fieldName),
            fieldName,
            elementType
        );

        var result = ReadColumnModifiers(
            modifiers,
            target,
            fieldName,
            ElementLambdaKind.Element,
            elementCall.Call,
            requireExplicitColumn: true,
            columnError: MappingDiagnostics.InvalidElementBagColumn
        );

        if (result.Failed || result.ColumnName is null)
        {
            return null;
        }

        if (result.Conversion is null && !IsDirectScalarElement(elementType))
        {
            _report(
                MappingDiagnostics.InvalidElementBagColumn,
                elementCall.Call,
                [
                    fieldName,
                    $"type '{TypeDisplay.Readable(elementType)}' is not a provider type or enum and requires .ConvertedBy<TConverter, TProvider>()",
                ]
            );

            return null;
        }

        return BuildColumn(
            target,
            result.ColumnName,
            result.Conversion,
            result.Getter,
            result.ValueIsPublic,
            result.ProviderIsText
        );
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
                [
                    LambdaName(ElementLambdaKind.Component),
                    fieldName,
                    "expected a single-parameter lambda",
                ]
            );

            return null;
        }

        var expressions = ExtractComponentExpressions(lambda, componentCall.Call, fieldName);

        if (expressions is null)
        {
            return null;
        }

        var fields = new ComponentFields(component);
        var columns = new List<MappedColumn>();
        var anyError = false;

        foreach (var expression in expressions)
        {
            var leaf = ReadComponentLeaf(
                expression,
                lambda.Parameter,
                fieldName,
                ownerName,
                component,
                fields
            );

            if (leaf is not ({ } column, { } leafField))
            {
                anyError = true;

                continue;
            }

            columns.Add(column);
            leafFields.Add(leafField);
        }

        if (anyError)
        {
            return null;
        }

        return ValidateComponentColumns(componentCall.Call, fieldName, fields, columns)
            ? columns
            : null;
    }

    private List<ExpressionSyntax>? ExtractComponentExpressions(
        DslLambda lambda,
        SyntaxNode call,
        string fieldName
    )
    {
        if (lambda.ExpressionBody is { } expr)
        {
            return [expr];
        }

        if (lambda.Block is not { } block)
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                call,
                [LambdaName(ElementLambdaKind.Component), fieldName, "lambda body is missing"]
            );

            return null;
        }

        var expressions = new List<ExpressionSyntax>();

        foreach (var statement in block.Statements)
        {
            if (
                statement is ExpressionStatementSyntax
                {
                    Expression: InvocationExpressionSyntax invocation
                }
            )
            {
                expressions.Add(invocation);
            }
            else
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    statement,
                    [
                        LambdaName(ElementLambdaKind.Component),
                        fieldName,
                        "expected only mapping call statements",
                    ]
                );

                return null;
            }
        }

        return expressions;
    }

    private List<BagCall>? ReadCallChain(
        ExpressionSyntax expression,
        string parameter,
        string fieldName,
        ElementLambdaKind lambdaKind
    )
    {
        var chain = new List<BagCall>();
        var current = expression;

        while (current is InvocationExpressionSyntax call)
        {
            var method = _boundMethod(call);

            if (method is null)
            {
                _report(
                    MappingDiagnostics.UnreadableElementBagLambda,
                    call,
                    [LambdaName(lambdaKind), fieldName, "the call could not be resolved"]
                );

                return null;
            }

            chain.Insert(0, new BagCall(call, method));
            current = (call.Expression as MemberAccessExpressionSyntax)?.Expression;
        }

        if (
            current is not IdentifierNameSyntax identifier
            || identifier.Identifier.ValueText != parameter
        )
        {
            var detail =
                lambdaKind == ElementLambdaKind.Element
                    ? "the chain must start at the lambda parameter"
                    : "each statement must start at the lambda parameter";

            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                expression,
                [LambdaName(lambdaKind), fieldName, detail]
            );

            return null;
        }

        return chain;
    }

    private (MappedColumn Column, IFieldSymbol LeafField)? ReadComponentLeaf(
        ExpressionSyntax expression,
        string parameter,
        string fieldName,
        string ownerName,
        INamedTypeSymbol component,
        ComponentFields fields
    )
    {
        var chain = ReadCallChain(expression, parameter, fieldName, ElementLambdaKind.Component);

        if (chain is null || chain.Count == 0)
        {
            return null;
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

            return null;
        }

        var target = ResolveComponentTarget(root, component, fields);

        if (target is not ({ } resolvedTarget, { } leafField))
        {
            return null;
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

            return null;
        }

        var accessorName = ownerName + resolvedTarget.Name;

        if (!_memberNames.Accepts(accessorName))
        {
            _report(
                MappingDiagnostics.InvalidMemberName,
                root.Call,
                [accessorName, $"{fieldName}.{resolvedTarget.FieldName}"]
            );

            return null;
        }

        var result = ReadColumnModifiers(
            modifiers,
            resolvedTarget,
            fieldName,
            ElementLambdaKind.Component,
            root.Call,
            requireExplicitColumn: false,
            columnError: MappingDiagnostics.InvalidElementComponent
        );

        if (result.Failed)
        {
            return null;
        }

        var finalColumn = result.ColumnName ?? ColumnNaming.ColumnName(resolvedTarget.Name);

        var column = BuildColumn(
            resolvedTarget,
            finalColumn,
            result.Conversion,
            result.Getter,
            result.ValueIsPublic,
            result.ProviderIsText
        );

        return (column, leafField);
    }

    private bool ValidateComponentColumns(
        SyntaxNode call,
        string fieldName,
        ComponentFields fields,
        List<MappedColumn> columns
    )
    {
        if (columns.Count == 0)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                call,
                [fieldName, "component element maps no column"]
            );

            return false;
        }

        var unmapped = fields.NotIn(columns.Select(c => c.FieldName)).ToList();

        if (unmapped.Count > 0)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                call,
                [fieldName, $"unmapped instance field(s): {string.Join(", ", unmapped)}"]
            );

            return false;
        }

        if (columns.All(c => c.NullHandling == NullHandling.ReadAsNull))
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                call,
                [fieldName, "at least one component leaf must be non-nullable"]
            );

            return false;
        }

        var anyError = false;

        var duplicateCols = columns
            .GroupBy(c => c.ColumnName, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .ToList();

        foreach (var group in duplicateCols)
        {
            _report(
                MappingDiagnostics.InvalidElementComponent,
                call,
                [fieldName, $"duplicate leaf column '{group.Key}'"]
            );

            anyError = true;
        }

        if (ReportCaseOnlyDuplicates(call, columns.Select(c => c.ColumnName).ToList()))
        {
            anyError = true;
        }

        return !anyError;
    }

    private ColumnModifiersResult ReadColumnModifiers(
        IReadOnlyList<BagCall> modifiers,
        FieldTarget target,
        string fieldName,
        ElementLambdaKind lambdaKind,
        SyntaxNode at,
        bool requireExplicitColumn,
        DiagnosticDescriptor columnError
    )
    {
        var state = new ColumnModifierState();

        foreach (var modifier in modifiers)
        {
            ApplyColumnModifier(state, modifier, target, fieldName, lambdaKind, columnError);
        }

        ApplyDefaultEnumStorage(state, target, at);

        if (requireExplicitColumn && !state.ColumnDeclared)
        {
            _report(columnError, at, [fieldName, "explicit .Column(\"...\") is required"]);

            state.Failed = true;
        }

        return state.ToResult();
    }

    private void ApplyColumnModifier(
        ColumnModifierState state,
        BagCall modifier,
        FieldTarget target,
        string fieldName,
        ElementLambdaKind lambdaKind,
        DiagnosticDescriptor columnError
    )
    {
        var name = modifier.Method.Name;

        if (name == JsonbStorageReader.AsJsonb)
        {
            ReportDisallowedJsonb(modifier.Call, target, fieldName, lambdaKind);

            state.Failed = true;

            return;
        }

        if (DisallowedModifiers.Contains(name))
        {
            _report(
                MappingDiagnostics.DisallowedElementBagModifier,
                modifier.Call,
                [fieldName, name, $"'{name}' is not allowed inside .{LambdaName(lambdaKind)}(...)"]
            );

            state.Failed = true;

            return;
        }

        switch (name)
        {
            case TorporNames.Column:
                ReadColumnNameModifier(state, modifier, fieldName, lambdaKind, columnError);

                break;

            case TorporNames.ConvertedBy:
                ReadConverterModifier(state, modifier, target, fieldName, columnError);

                break;

            case EnumStorageReader.AsInteger:
            case EnumStorageReader.AsString:
            case EnumStorageReader.AsNativeEnum:
                ReadEnumStorageModifier(state, modifier, target, fieldName, columnError);

                break;

            default:
                _report(
                    MappingDiagnostics.DisallowedElementBagModifier,
                    modifier.Call,
                    [
                        fieldName,
                        name,
                        $"'{name}' is not allowed inside .{LambdaName(lambdaKind)}(...)",
                    ]
                );

                state.Failed = true;

                break;
        }
    }

    private void ReportDisallowedJsonb(
        SyntaxNode call,
        FieldTarget target,
        string fieldName,
        ElementLambdaKind lambdaKind
    )
    {
        if (lambdaKind == ElementLambdaKind.Component)
        {
            _report(
                MappingDiagnostics.UnsupportedJsonbStorage,
                call,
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
                call,
                [
                    fieldName,
                    JsonbStorageReader.AsJsonb,
                    "scalar element collections cannot be stored as jsonb",
                ]
            );
        }
    }

    private void ReadColumnNameModifier(
        ColumnModifierState state,
        BagCall modifier,
        string fieldName,
        ElementLambdaKind lambdaKind,
        DiagnosticDescriptor columnError
    )
    {
        if (state.ColumnDeclared)
        {
            _report(
                columnError,
                modifier.Call,
                [fieldName, ".Column(...) may be called at most once"]
            );

            state.Failed = true;

            return;
        }

        state.ColumnDeclared = true;

        var arg = DslArgument.For(modifier.Call, modifier.Method, TorporNames.NameParameter);
        var constant = arg is null ? default : _model.GetConstantValue(arg, _cancellation);

        if (constant is not { HasValue: true, Value: string col })
        {
            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                modifier.Call,
                [
                    LambdaName(lambdaKind),
                    fieldName,
                    ".Column(...) requires a compile-time constant string",
                ]
            );

            state.Failed = true;
        }
        else if (string.IsNullOrWhiteSpace(col))
        {
            _report(
                columnError,
                modifier.Call,
                [fieldName, ".Column(...) must not be empty or whitespace"]
            );

            state.Failed = true;
        }
        else
        {
            state.ColumnName = col;
        }
    }

    private void ReadConverterModifier(
        ColumnModifierState state,
        BagCall modifier,
        FieldTarget target,
        string fieldName,
        DiagnosticDescriptor columnError
    )
    {
        if (state.StorageMethod is not null || state.Conversion is not null)
        {
            _report(
                columnError,
                modifier.Call,
                [fieldName, "storage or converter is declared more than once"]
            );

            state.Failed = true;

            return;
        }

        state.StorageMethod = TorporNames.ConvertedBy;
        var parsed = ReadConvertedBy(modifier, target);

        if (parsed is null)
        {
            state.Failed = true;

            return;
        }

        (state.Conversion, state.Getter, state.ValueIsPublic, state.ProviderIsText) = parsed.Value;
    }

    private void ReadEnumStorageModifier(
        ColumnModifierState state,
        BagCall modifier,
        FieldTarget target,
        string fieldName,
        DiagnosticDescriptor columnError
    )
    {
        var name = modifier.Method.Name;

        if (state.StorageMethod is not null || state.Conversion is not null)
        {
            _report(
                columnError,
                modifier.Call,
                [fieldName, "storage or converter is declared more than once"]
            );

            state.Failed = true;

            return;
        }

        if (EnumStorageReader.EnumOf(target.FieldType) is not { } enumType)
        {
            _report(
                columnError,
                modifier.Call,
                [fieldName, $"'{name}' can only be used on enum elements"]
            );

            state.Failed = true;

            return;
        }

        state.StorageMethod = name;
        var enumConversion = _enums.Read(modifier.Call, modifier.Method, enumType);

        if (enumConversion is null)
        {
            state.Failed = true;

            return;
        }

        state.Conversion = enumConversion;
        state.Getter = ColumnConversionRules.EnumGetter(enumConversion.Provider);
        state.ValueIsPublic = ColumnConversionRules.IsPublicType(enumType);
        state.ProviderIsText = false;
    }

    private void ApplyDefaultEnumStorage(
        ColumnModifierState state,
        FieldTarget target,
        SyntaxNode at
    )
    {
        if (
            state.Failed
            || state.Conversion is not null
            || state.StorageMethod is not null
            || EnumStorageReader.EnumOf(target.FieldType) is not { } defaultEnum
        )
        {
            return;
        }

        var enumConversion = _enums.Default(defaultEnum, at);

        if (enumConversion is null)
        {
            state.Failed = true;

            return;
        }

        state.Conversion = enumConversion;
        state.Getter = ColumnConversionRules.EnumGetter(enumConversion.Provider);
        state.ValueIsPublic = ColumnConversionRules.IsPublicType(defaultEnum);
        state.ProviderIsText = false;
    }

    private (
        ColumnConversion Conversion,
        TypedGetter Getter,
        bool ValueIsPublic,
        bool ProviderIsText
    )? ReadConvertedBy(BagCall convertedBy, FieldTarget target)
    {
        var isLifted = TorporNames.IsNullableColumnConversion(convertedBy.Method.ContainingType);

        if (!isLifted && ColumnConversionRules.NonNullableDomainOf(target.FieldType) is { } nonNull)
        {
            _report(
                MappingDiagnostics.NullableConverterField,
                convertedBy.Call,
                [target.Description, TypeDisplay.Readable(nonNull)]
            );

            return null;
        }

        if (ResolveConversionTypes(convertedBy, target.FieldType, isLifted) is not { } types)
        {
            return null;
        }

        var (converter, domain, provider) = types;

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

        var conversion = new ConverterConversion(
            TypeDisplay.Qualified(converter),
            TypeDisplay.Qualified(domain),
            TypeDisplay.Qualified(provider),
            ColumnConversionRules.RegistrationOf(domain)
        );

        return (
            conversion,
            TypedGetters.Of(provider),
            ColumnConversionRules.IsPublicType(domain),
            provider.SpecialType == SpecialType.System_String
        );
    }

    private (FieldTarget Target, IFieldSymbol Field)? ResolveComponentTarget(
        BagCall root,
        INamedTypeSymbol component,
        ComponentFields fields
    )
    {
        var target = ParseComponentTarget(root, component);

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

    private FieldTarget? ParseComponentTarget(BagCall root, INamedTypeSymbol component)
    {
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
                    [
                        LambdaName(ElementLambdaKind.Component),
                        component.Name,
                        "Field(...) requires a non-empty constant name",
                    ]
                );

                return null;
            }

            return new FieldTarget(
                ColumnSource.Field,
                GeneratedMemberNames.Of(name),
                name,
                root.Method.TypeArguments[0]
            );
        }

        if (root.Method.Name == TorporNames.Property)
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
                return new FieldTarget(
                    ColumnSource.Property,
                    GeneratedMemberNames.Of(property.Name),
                    BackingFields.BackingField(property.Name),
                    property.Type
                );
            }

            _report(
                MappingDiagnostics.UnreadableElementBagLambda,
                root.Call,
                [
                    LambdaName(ElementLambdaKind.Component),
                    component.Name,
                    "Property(...) requires a direct auto-property selector",
                ]
            );
        }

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

    private static Dictionary<string, string> CollectTakenAccessors(
        IReadOnlyList<MemberMap> members,
        IReadOnlyList<CollectionMap> collections
    )
    {
        var taken = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var member in members)
        {
            foreach (var accessor in member.AccessorNames)
            {
                taken[accessor] = accessor;
            }
        }

        foreach (var collection in collections)
        {
            foreach (var accessor in collection.AccessorNames)
            {
                taken[accessor] = accessor;
            }
        }

        return taken;
    }

    private static (
        ITypeSymbol Converter,
        ITypeSymbol Domain,
        ITypeSymbol Provider
    )? ResolveConversionTypes(BagCall convertedBy, ITypeSymbol fieldType, bool isLifted)
    {
        var typeArgs = convertedBy.Method.TypeArguments;

        if (isLifted)
        {
            return typeArgs.Length == 3 ? (typeArgs[0], typeArgs[1], typeArgs[2]) : null;
        }

        if (typeArgs.Length != 2)
        {
            return null;
        }

        var converter = typeArgs[0];
        var provider = typeArgs[1];
        var domain = ColumnConversionRules.DeclaredDomain(converter, provider, fieldType)
            ?? fieldType;

        return (converter, domain, provider);
    }

    private static ExpressionSyntax? SingleChainBody(DslLambda lambda) =>
        lambda.ExpressionBody is { } expr ? expr
        : lambda.Block is { Statements.Count: 1 } block
        && block.Statements[0] is ExpressionStatementSyntax { Expression: { } stmt }
            ? stmt
        : null;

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
        ColumnConversionRules.IsNullableValue(type)
        || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated);

    private static bool IsDirectScalarElement(ITypeSymbol type) =>
        type.SpecialType == SpecialType.System_String
        || type.TypeKind == TypeKind.Enum
        || (type.IsValueType && ProviderTypes.Contains(type));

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

    private static string LambdaName(ElementLambdaKind kind) =>
        kind == ElementLambdaKind.Element ? "Element" : "Component";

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
        var readType = ColumnConversionRules.ReadValueType(target.FieldType);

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
            valueIsPublic ?? ColumnConversionRules.IsPublicType(readType),
            providerIsText ?? readType.SpecialType == SpecialType.System_String
        );
    }

    internal readonly record struct BagCall(InvocationExpressionSyntax Call, IMethodSymbol Method);

    private enum ElementLambdaKind
    {
        Element,
        Component,
    }

    private sealed class BagModifierState
    {
        public string? Schema { get; set; }

        public bool SchemaDeclared { get; set; }

        public string? Table { get; set; }

        public bool TableDeclared { get; set; }

        public List<string>? KeyColumns { get; set; }

        public bool KeyDeclared { get; set; }

        public string? ExplicitTenantColumn { get; set; }

        public bool TenantDeclared { get; set; }

        public int BatchSize { get; set; } = 1;

        public bool BatchSizeDeclared { get; set; }

        public bool OptimisticLock { get; set; } = true;

        public bool OptimisticLockDeclared { get; set; }

        public bool ExplicitOptimisticLockTrue { get; set; }

        public BagCall? ElementCall { get; set; }

        public BagCall? ComponentCall { get; set; }

        public bool HasError { get; set; }
    }

    private sealed class ColumnModifierState
    {
        public string? ColumnName { get; set; }

        public bool ColumnDeclared { get; set; }

        public ColumnConversion? Conversion { get; set; }

        public TypedGetter? Getter { get; set; }

        public bool? ValueIsPublic { get; set; }

        public bool? ProviderIsText { get; set; }

        public string? StorageMethod { get; set; }

        public bool Failed { get; set; }

        public ColumnModifiersResult ToResult() =>
            new(ColumnName, Conversion, Getter, ValueIsPublic, ProviderIsText, Failed);
    }

    private readonly record struct ColumnModifiersResult(
        string? ColumnName,
        ColumnConversion? Conversion,
        TypedGetter? Getter,
        bool? ValueIsPublic,
        bool? ProviderIsText,
        bool Failed
    );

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
