using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Documents;
using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Pipeline;
using Torpor.Layout;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Reads the constructor body of one <c>ClassMapping&lt;TEntity&gt;</c> into an <see cref="EntityMap"/>,
/// without executing it. Anything that cannot be read statically becomes a diagnostic.
/// </summary>
internal sealed class MappingReader
{
    private const string EquatableMetadataName = "System.IEquatable`1";

    private const string GeneratedVersionColumn = "xmin";

    private static readonly HashSet<string> SystemColumns = new(
        ["xmin", "xmax", "cmin", "cmax", "ctid", "tableoid"],
        StringComparer.Ordinal
    );

    private static readonly HashSet<string> SubclassRootOnlyMethods = new(
        [
            TorporNames.Table,
            TorporNames.Schema,
            TorporNames.Id,
            TorporNames.ComponentAsId,
            TorporNames.Version,
            TorporNames.TenantId,
            TorporNames.Mutable,
            TorporNames.Discriminator,
        ],
        StringComparer.Ordinal
    );

    private readonly SemanticModel _model;
    private readonly INamedTypeSymbol _entity;
    private readonly INamedTypeSymbol? _equatable;
    private readonly GeneratedMemberNames _memberNames;
    private readonly CancellationToken _cancellation;
    private readonly EnumStorageReader _enums;
    private readonly ElementBagReader _elementBags;
    private readonly ManyToManyReader _manyToMany;
    private readonly EnumStorageReader _discriminatorEnums;
    private readonly JsonbStorageReader _documents;
    private readonly List<PipelineDiagnostic> _diagnostics = [];
    private readonly List<MemberMap> _members = [];
    private readonly List<CollectionMap> _collections = [];
    private readonly List<string> _tables = [];
    private readonly HashSet<string> _diagnosedVersions = [];
    private readonly ReadPurpose _purpose;
    private readonly INamedTypeSymbol? _referenceType;
    private readonly List<IFieldSymbol> _usedFields = [];
    private readonly List<(SyntaxNode Call, string Field)> _orphanDeletingCollections = [];
    private readonly bool _isSubclass;
    private readonly EquatableArray<string> _ancestors;

    private ITypeSymbol? _idType;
    private string? _schema;
    private bool _schemaDeclared;
    private bool _mutable = true;
    private bool _mutableDeclared;
    private DiscriminatorSpec? _discriminator;
    private bool _discriminatorDeclared;
    private string? _discriminatorColumn;
    private DiscriminatorValueSpec? _discriminatorValue;
    private bool _discriminatorValueDeclared;
    private int _blockingCount;

    private MappingReader(
        SemanticModel model,
        INamedTypeSymbol entity,
        string typeStem,
        bool isSubclass,
        ReadPurpose purpose,
        INamedTypeSymbol? referenceType,
        CancellationToken cancellation
    )
    {
        _model = model;
        _entity = entity;
        _isSubclass = isSubclass;
        _ancestors = isSubclass ? AncestorsOf(entity) : default;
        _purpose = purpose;
        _referenceType = referenceType;
        _equatable = model.Compilation.GetTypeByMetadataName(EquatableMetadataName);
        _memberNames = new GeneratedMemberNames(typeStem);
        _cancellation = cancellation;

        _enums = new EnumStorageReader(
            model,
            GeneratedCodeNames.NamespaceOf(model.Compilation.AssemblyName),
            (descriptor, node, arguments) => Report(descriptor, node, arguments),
            cancellation
        );

        _discriminatorEnums = new EnumStorageReader(
            model,
            GeneratedCodeNames.NamespaceOf(model.Compilation.AssemblyName),
            (descriptor, node, arguments) =>
            {
                var reason = string.Format(
                    CultureInfo.InvariantCulture,
                    descriptor.MessageFormat.ToString(CultureInfo.InvariantCulture),
                    arguments
                );

                Report(
                    MappingDiagnostics.InvalidDiscriminatorEnumStorage,
                    node,
                    _discriminatorColumn ?? "discriminator",
                    reason
                );
            },
            cancellation
        );

        _documents = new JsonbStorageReader(
            model,
            (descriptor, node, arguments) => Report(descriptor, node, arguments),
            cancellation
        );

        _manyToMany = new ManyToManyReader(
            model,
            _memberNames,
            (call, method) =>
                ConstantName(
                    new DslCall(call, method),
                    method.Name == TorporNames.Inverse
                        ? TorporNames.TargetFieldParameter
                        : TorporNames.FieldParameter
                ),
            RequireVisible,
            PublicType,
            (descriptor, node, arguments) => Report(descriptor, node, arguments),
            UseCollectionField,
            cancellation
        );

        _elementBags = new ElementBagReader(
            model,
            entity,
            _memberNames,
            _enums,
            BoundMethod,
            IsEquatableToItself,
            RequireVisible,
            (call, method) => ColumnNamesOf(new DslCall(call, method)),
            (descriptor, node, arguments) => Report(descriptor, node, arguments),
            UseField,
            UseField,
            ReadsFieldUse,
            cancellation
        );
    }

    private bool HasBlockingDiagnostics => _blockingCount > 0;

    private bool ReadsFieldUse => _purpose == ReadPurpose.FieldUse;

    private MappingResult ReadMapping(ClassDeclarationSyntax declaration, INamedTypeSymbol mapping)
    {
        if (
            mapping.IsGenericType
            || mapping.ContainingType is not null
            || declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
        )
        {
            Report(MappingDiagnostics.UnsupportedMappingClass, declaration.Identifier);

            return Result(null, declaration, mapping);
        }

        if (EntityMap.TypeStemOf(mapping.Name) is not { } typeStem)
        {
            Report(MappingDiagnostics.InvalidMappingName, declaration.Identifier, mapping.Name);

            return Result(null, declaration, mapping);
        }

        var constructors = declaration
            .Members.OfType<ConstructorDeclarationSyntax>()
            .Where(constructor => !constructor.Modifiers.Any(SyntaxKind.StaticKeyword))
            .ToList();

        if (constructors.Count != 1 || constructors[0].ParameterList.Parameters.Count != 0)
        {
            Report(MappingDiagnostics.UnsupportedConstructor, declaration.Identifier);

            return Result(null, declaration, mapping);
        }

        var constructor = constructors[0];
        var body = ExpressionsOf(constructor.ExpressionBody?.Expression, constructor.Body);

        foreach (var expression in body)
        {
            if (_isSubclass)
            {
                ReadSubclassDeclaration(expression);
            }
            else
            {
                ReadEntityDeclaration(expression);
            }
        }

        if (!_isSubclass)
        {
            ReportImmutableOrphanDeletion();
            RequireExactlyOnce(declaration, constructor, TorporNames.Table);
            RequireExactlyOnce(declaration, constructor, TorporNames.Id);
            CheckRootDiscriminatorValue(declaration);

            _elementBags.Validate(
                declaration,
                _tables.Count == 1 ? new MappedTable(_schema, _tables[0]) : null,
                _members.FirstOrDefault(member => member.IsIdentity)?.Columns.Count ?? 0,
                _members.FirstOrDefault(member => member.IsTenant),
                _members.FirstOrDefault(member => member.IsVersion),
                _mutable,
                _members,
                _collections,
                _manyToMany.Maps.Select(collection => collection.Name)
            );
        }
        else
        {
            _elementBags.ValidateDeclared(declaration, _members, _collections);
        }

        ShareReferenceColumns();
        ReportDuplicateColumns(declaration);
        ReportSystemColumns(declaration);
        ReportDuplicateMembers(declaration);
        ReportSharedInverses(declaration);
        ReportUnusableComponentAccessors(declaration);

        ReportGeneratedTypeConflicts(declaration, mapping, typeStem);

        if (HasBlockingDiagnostics)
        {
            return Result(null, declaration, mapping);
        }

        if (_isSubclass)
        {
            var subclass = SubclassOf(mapping, typeStem);
            ReportCriteriaNameConflicts(declaration, subclass);

            return Result(null, declaration, mapping, HasBlockingDiagnostics ? null : subclass);
        }

        var map = MapOf(mapping, typeStem);
        ReportCriteriaNameConflicts(declaration, map);

        // Any blocking diagnostic above rejects the mapping.
        return Result(HasBlockingDiagnostics ? null : map, declaration, mapping);
    }

    /// <summary>The map of a mapping read without diagnostics, so its single table is known.</summary>
    private EntityMap MapOf(INamedTypeSymbol mapping, string typeStem) =>
        new(
            mapping.ContainingNamespace.IsGlobalNamespace
                ? null
                : mapping.ContainingNamespace.ToDisplayString(),
            mapping.Name,
            typeStem,
            TypeDisplay.Qualified(_entity),
            TypeDisplay.Readable(_entity),
            _entity.Name,
            ClrIdentity.MetadataNameOf(mapping),
            ClrIdentity.KeyOf(_entity),
            new MappedTable(_schema, _tables[0]),
            EquatableArray.From(_members),
            IdentityKeyOf(_idType),
            EquatableArray.From(_collections),
            PublicType(_entity),
            PublicType(mapping),
            _mutable,
            _discriminator,
            _discriminatorValue,
            ElementCollections: _elementBags.Maps,
            ManyToMany: _manyToMany.Maps
        );

    private SubclassMap SubclassOf(INamedTypeSymbol mapping, string typeStem) =>
        new(
            mapping.ContainingNamespace.IsGlobalNamespace
                ? null
                : mapping.ContainingNamespace.ToDisplayString(),
            mapping.Name,
            typeStem,
            TypeDisplay.Qualified(_entity),
            TypeDisplay.Readable(_entity),
            _entity.Name,
            ClrIdentity.MetadataNameOf(mapping),
            ClrIdentity.KeyOf(_entity),
            _entity.IsAbstract,
            _ancestors,
            _discriminatorValue,
            EquatableArray.From(_members),
            EquatableArray.From(_collections),
            PublicType(_entity),
            PublicType(mapping),
            EquatableArray.From(
                _orphanDeletingCollections.Select(entry => new OrphanDeletingCollection(
                    entry.Field,
                    SourceSpan.Of(entry.Call)
                ))
            ),
            ElementCollections: _elementBags.Maps,
            TakenAssociationsNamespace: IsTaken(
                mapping,
                GeneratedCodeNames.AssociationsTypeOf(typeStem)
            )
                ? mapping.ContainingNamespace.ToDisplayString()
                : null
        );

    /// <summary>
    /// The CLR identity of the identifier type, for the references that point to this entity. A
    /// mapping read without diagnostics declares exactly one identifier (TORP0004).
    /// </summary>
    private static string IdentityKeyOf(ITypeSymbol? idType) =>
        ClrIdentity.KeyOf(
            idType ?? throw new InvalidOperationException("The mapping has no identifier.")
        );

    private List<ExpressionSyntax> ExpressionsOf(
        ExpressionSyntax? expressionBody,
        BlockSyntax? block
    )
    {
        if (expressionBody is not null)
        {
            return [expressionBody];
        }

        var expressions = new List<ExpressionSyntax>();

        foreach (var statement in block?.Statements ?? [])
        {
            if (
                statement is ExpressionStatementSyntax
                {
                    Expression: InvocationExpressionSyntax call
                }
            )
            {
                expressions.Add(call);

                continue;
            }

            Report(MappingDiagnostics.UnsupportedStatement, statement, statement.Kind().ToString());
        }

        return expressions;
    }

    private void ReadEntityDeclaration(ExpressionSyntax expression)
    {
        if (
            !TryReadChain(
                expression,
                TorporNames.IsClassMapping,
                out var chain,
                reportUnsupported: false
            )
        )
        {
            if (!TryReportDiscriminatorConvertedBy(expression))
            {
                Report(MappingDiagnostics.UnsupportedStatement, expression, expression.ToString());
            }

            return;
        }

        var root = chain.Root;

        switch (root.Method.Name)
        {
            case TorporNames.Schema:
                AddSchema(root);

                break;

            case TorporNames.Table:
                AddTable(root);

                break;

            case TorporNames.Discriminator:
                AddDiscriminator(root, chain.Modifiers);

                break;

            case TorporNames.DiscriminatorValue:
                AddDiscriminatorValue(root);

                break;

            case TorporNames.Mutable:
                AddMutable(root);

                break;

            case TorporNames.Id:
                AddField(MemberKind.Id, root, chain.Modifiers);

                break;

            case TorporNames.Field:
                AddField(MemberKind.Field, root, chain.Modifiers);

                break;

            case TorporNames.Property:
                AddProperty(root, chain.Modifiers);

                break;

            case TorporNames.Version:
                AddVersion(root, chain.Modifiers);

                break;

            case TorporNames.TenantId:
                AddTenant(root, chain.Modifiers);

                break;

            case TorporNames.Component:
                AddComponent(root);

                break;

            case TorporNames.ComponentAsId:
                AddComponent(root, identity: true);

                break;

            case TorporNames.ManyToOne:
                AddReference(root, chain.Modifiers);

                break;

            case TorporNames.OneToMany:
                AddCollection(root, chain.Modifiers);

                break;

            case TorporNames.ManyToMany:
                ReportRepeatedSettings(chain.Modifiers);

                _manyToMany.Add(
                    new ManyToManyReader.Call(root.Call, root.Method),
                    [
                        .. chain.Modifiers.Select(modifier => new ManyToManyReader.Call(
                            modifier.Call,
                            modifier.Method
                        )),
                    ]
                );

                break;

            case TorporNames.Bag:
                AddBag(root, chain.Modifiers);

                break;

            default:
                Report(MappingDiagnostics.UnsupportedStatement, root.Call, root.Call.ToString());

                break;
        }
    }

    private void ReadSubclassDeclaration(ExpressionSyntax expression)
    {
        if (RootOnlyCallOf(expression) is { } forbidden)
        {
            Report(
                MappingDiagnostics.RootOnlySettingOnSubclass,
                expression,
                _entity.Name,
                forbidden
            );

            return;
        }

        if (!TryReadChain(expression, TorporNames.IsSubclassMapping, out var chain))
        {
            return;
        }

        var root = chain.Root;

        switch (root.Method.Name)
        {
            case TorporNames.DiscriminatorValue:
                AddDiscriminatorValue(root);

                break;

            case TorporNames.Field:
                AddField(MemberKind.Field, root, chain.Modifiers);

                break;

            case TorporNames.Property:
                AddProperty(root, chain.Modifiers);

                break;

            case TorporNames.Component:
                AddComponent(root);

                break;

            case TorporNames.ManyToOne:
                AddReference(root, chain.Modifiers);

                break;

            case TorporNames.OneToMany:
                AddCollection(root, chain.Modifiers);

                break;

            case TorporNames.Bag:
                AddBag(root, chain.Modifiers);

                break;

            default:
                Report(MappingDiagnostics.UnsupportedStatement, root.Call, root.Call.ToString());

                break;
        }
    }

    private void AddBag(DslCall root, IReadOnlyList<DslCall> modifiers) =>
        _elementBags.Add(
            new ElementBagReader.BagCall(root.Call, root.Method),
            [
                .. modifiers.Select(modifier => new ElementBagReader.BagCall(
                    modifier.Call,
                    modifier.Method
                )),
            ]
        );

    private void AddDiscriminator(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        if (_discriminatorDeclared)
        {
            Report(
                MappingDiagnostics.RepeatedDiscriminatorSetting,
                root.Call,
                TorporNames.Discriminator,
                _entity.Name
            );

            return;
        }

        _discriminatorDeclared = true;

        if (root.Method.TypeArguments.Length != 1)
        {
            return;
        }

        var column = ConstantName(root, TorporNames.ColumnParameter);
        _discriminatorColumn = column;

        var rawType = root.Method.TypeArguments[0];

        if (rawType.TypeKind == TypeKind.Error)
        {
            return;
        }

        if (DiscriminatorKindOf(rawType) is not { } kind)
        {
            Report(
                MappingDiagnostics.InvalidDiscriminatorType,
                root.Call,
                column ?? "discriminator",
                TypeDisplay.Readable(rawType)
            );

            return;
        }

        var type = rawType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        if (ReadDiscriminatorStorage(root.Call, kind, type, modifiers, column) is not { } storage)
        {
            return;
        }

        if (column is null)
        {
            return;
        }

        _discriminator = new DiscriminatorSpec(
            column,
            kind,
            ClrIdentity.KeyOf(type),
            TypeDisplay.Qualified(type),
            TypeDisplay.Readable(type),
            storage.ProviderType,
            storage.Getter,
            EnumConstant.Of(type),
            storage.EnumStorage
        );
    }

    private (
        EnumStorage? EnumStorage,
        string ProviderType,
        TypedGetter Getter
    )? ReadDiscriminatorStorage(
        InvocationExpressionSyntax rootCall,
        DiscriminatorKind kind,
        ITypeSymbol type,
        IReadOnlyList<DslCall> modifiers,
        string? column
    )
    {
        if (kind == DiscriminatorKind.Enum)
        {
            var conversion = ReadDiscriminatorEnumStorage(
                rootCall,
                modifiers,
                (INamedTypeSymbol)type,
                column
            );

            if (conversion is null)
            {
                return null;
            }

            var enumStorage = conversion.Storage;
            var providerType = enumStorage.ProviderType;
            var getter = providerType switch
            {
                "short" => TypedGetter.Int16,
                "int" => TypedGetter.Int32,
                "long" => TypedGetter.Int64,
                _ => TypedGetter.String,
            };

            return (enumStorage, providerType, getter);
        }

        if (modifiers.Count > 0)
        {
            foreach (var modifier in modifiers)
            {
                if (
                    modifier.Method.Name
                    is EnumStorageReader.AsInteger
                        or EnumStorageReader.AsString
                        or EnumStorageReader.AsNativeEnum
                )
                {
                    Report(
                        MappingDiagnostics.InvalidDiscriminatorEnumStorage,
                        modifier.Call,
                        column ?? "discriminator",
                        $"'{modifier.Method.Name}' applies only to enum discriminators"
                    );
                }
                else
                {
                    Report(
                        MappingDiagnostics.UnsupportedStatement,
                        modifier.Call,
                        modifier.Call.ToString()
                    );
                }
            }

            return null;
        }

        return (null, TypeDisplay.Qualified(type), TypedGetters.Of(type));
    }

    private EnumConversion? ReadDiscriminatorEnumStorage(
        InvocationExpressionSyntax rootCall,
        IReadOnlyList<DslCall> modifiers,
        INamedTypeSymbol enumType,
        string? column
    )
    {
        if (modifiers.Count == 0)
        {
            return _discriminatorEnums.Default(enumType, rootCall) as EnumConversion;
        }

        string? previous = null;
        EnumConversion? result = null;
        var invalid = false;

        foreach (var modifier in modifiers)
        {
            if (
                modifier.Method.Name
                is not (
                    EnumStorageReader.AsInteger
                    or EnumStorageReader.AsString
                    or EnumStorageReader.AsNativeEnum
                )
            )
            {
                Report(
                    MappingDiagnostics.UnsupportedStatement,
                    modifier.Call,
                    modifier.Call.ToString()
                );
                invalid = true;

                continue;
            }

            if (previous is not null)
            {
                Report(
                    MappingDiagnostics.InvalidDiscriminatorEnumStorage,
                    modifier.Call,
                    column ?? "discriminator",
                    "enum storage is declared more than once"
                );
                invalid = true;

                continue;
            }

            previous = modifier.Method.Name;
            result =
                _discriminatorEnums.Read(modifier.Call, modifier.Method, enumType)
                as EnumConversion;
        }

        return invalid ? null : result;
    }

    private void AddDiscriminatorValue(DslCall root)
    {
        if (_discriminatorValueDeclared)
        {
            Report(
                MappingDiagnostics.RepeatedDiscriminatorSetting,
                root.Call,
                TorporNames.DiscriminatorValue,
                _entity.Name
            );

            return;
        }

        _discriminatorValueDeclared = true;

        if (_entity.IsAbstract)
        {
            Report(MappingDiagnostics.AbstractDiscriminatorValue, root.Call, _entity.Name);

            return;
        }

        if (root.Method.TypeArguments.Length != 1)
        {
            return;
        }

        var valueType = root.Method.TypeArguments[0];

        if (valueType.TypeKind == TypeKind.Error)
        {
            return;
        }

        var expectedDisplay = _discriminator?.TypeDisplay ?? TypeDisplay.Readable(valueType);
        var argument = DslArgument.For(root.Call, root.Method, TorporNames.ValueParameter);
        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is not { HasValue: true, Value: { } value })
        {
            Report(
                MappingDiagnostics.InvalidDiscriminatorValue,
                root.Call,
                _entity.Name,
                expectedDisplay
            );

            return;
        }

        var kind = DiscriminatorKindOf(valueType);

        if (kind is null)
        {
            Report(
                MappingDiagnostics.InvalidDiscriminatorValue,
                root.Call,
                _entity.Name,
                expectedDisplay
            );

            return;
        }

        var nonNullType = valueType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        var valueIdentity = ClrIdentity.KeyOf(nonNullType);

        if (_discriminator is not null && valueIdentity != _discriminator.TypeIdentity)
        {
            Report(
                MappingDiagnostics.InvalidDiscriminatorValue,
                root.Call,
                _entity.Name,
                _discriminator.TypeDisplay
            );

            return;
        }

        var (key, display, literal) = FormatDiscriminatorValue(kind.Value, nonNullType, value);

        _discriminatorValue = new DiscriminatorValueSpec(
            valueIdentity,
            TypeDisplay.Readable(nonNullType),
            key,
            display,
            literal,
            SourceSpan.Of(root.Call),
            kind.Value == DiscriminatorKind.Enum ? EnumStorageReader.ValueOf(value) : 0
        );
    }

    private void CheckRootDiscriminatorValue(ClassDeclarationSyntax declaration)
    {
        if (_discriminator is not null && !_entity.IsAbstract && !_discriminatorValueDeclared)
        {
            Report(
                MappingDiagnostics.MissingDiscriminatorValue,
                declaration.Identifier,
                _entity.Name
            );
        }
        else if (
            _discriminator is not null
            && _discriminatorValue is not null
            && _discriminatorValue.ValueTypeIdentity != _discriminator.TypeIdentity
        )
        {
            Add(
                MappingDiagnostics.InvalidDiscriminatorValue,
                _discriminatorValue.Call ?? SourceSpan.Of(declaration.Identifier),
                [_entity.Name, _discriminator.TypeDisplay]
            );
        }
        else if (
            !_discriminatorDeclared
            && _discriminatorValueDeclared
            && !_entity.IsAbstract
            && _discriminatorValue is not null
        )
        {
            Report(
                MappingDiagnostics.InvalidDiscriminatorValue,
                declaration.Identifier,
                _entity.Name,
                "a declared Discriminator"
            );
        }
    }

    private bool TryReportDiscriminatorConvertedBy(ExpressionSyntax expression)
    {
        var current = expression;
        InvocationExpressionSyntax? convertedBy = null;

        while (
            current
                is InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax access,
                } invocation
        )
        {
            if (access.Expression is ThisExpressionSyntax or BaseExpressionSyntax)
            {
                break;
            }

            if (access.Name.Identifier.ValueText == TorporNames.ConvertedBy)
            {
                convertedBy = invocation;
            }

            current = access.Expression;
        }

        if (
            convertedBy is not null
            && current is InvocationExpressionSyntax rootCall
            && BoundMethod(rootCall) is { Name: TorporNames.Discriminator } method
            && TorporNames.IsClassMapping(method.ContainingType)
        )
        {
            var column = ConstantName(new DslCall(rootCall, method), TorporNames.ColumnParameter);

            Report(
                MappingDiagnostics.InvalidDiscriminatorEnumStorage,
                convertedBy,
                column ?? "discriminator",
                "ConvertedBy cannot be combined with a discriminator column"
            );

            return true;
        }

        return false;
    }

    private static string? RootOnlyCallOf(ExpressionSyntax expression)
    {
        var current = expression;

        while (current is InvocationExpressionSyntax invocation)
        {
            switch (invocation.Expression)
            {
                case IdentifierNameSyntax identifier
                    when SubclassRootOnlyMethods.Contains(identifier.Identifier.ValueText):
                    return identifier.Identifier.ValueText;

                case GenericNameSyntax generic
                    when SubclassRootOnlyMethods.Contains(generic.Identifier.ValueText):
                    return generic.Identifier.ValueText;

                case MemberAccessExpressionSyntax
                {
                    Expression: ThisExpressionSyntax or BaseExpressionSyntax,
                    Name: SimpleNameSyntax memberName,
                } when SubclassRootOnlyMethods.Contains(memberName.Identifier.ValueText):
                    return memberName.Identifier.ValueText;

                case MemberAccessExpressionSyntax access:
                    current = access.Expression;

                    continue;

                default:
                    return null;
            }
        }

        return null;
    }

    private static DiscriminatorKind? DiscriminatorKindOf(ITypeSymbol type)
    {
        if (
            type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            || (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.Annotated)
        )
        {
            return null;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            return DiscriminatorKind.Enum;
        }

        return type.SpecialType switch
        {
            SpecialType.System_String => DiscriminatorKind.String,
            SpecialType.System_Int32 => DiscriminatorKind.Int32,
            SpecialType.System_Char => DiscriminatorKind.Char,
            _ => null,
        };
    }

    private static (string Key, string Display, string Literal) FormatDiscriminatorValue(
        DiscriminatorKind kind,
        ITypeSymbol type,
        object value
    )
    {
        switch (kind)
        {
            case DiscriminatorKind.String:
                var text = (string)value;
                var quoted = Torpor.Generators.Emission.GeneratedSyntax.Literal(text);

                return ("s:" + text, quoted, quoted);

            case DiscriminatorKind.Int32:
                var number = ((int)value).ToString(CultureInfo.InvariantCulture);

                return ("i:" + number, number, number);

            case DiscriminatorKind.Char:
                var ch = (char)value;
                var code = ((int)ch).ToString(CultureInfo.InvariantCulture);
                var charLiteral = SymbolDisplay.FormatPrimitive(
                    ch,
                    quoteStrings: true,
                    useHexadecimalNumbers: false
                );

                return ("c:" + code, charLiteral, charLiteral);

            case DiscriminatorKind.Enum:
                var numeric = EnumStorageReader.ValueOf(value);
                // The constant as its underlying type writes it, so a ulong stays unsigned.
                var numericText = Convert.ToString(value, CultureInfo.InvariantCulture)!;

                var member = type.GetMembers()
                    .OfType<IFieldSymbol>()
                    .FirstOrDefault(field =>
                        field.IsConst
                        && field.HasConstantValue
                        && EnumStorageReader.ValueOf(field.ConstantValue!) == numeric
                    );

                var enumDisplay = member is null
                    ? $"({TypeDisplay.Readable(type)}){numericText}"
                    : $"{TypeDisplay.Readable(type)}.{member.Name}";

                // Parentheses keep a negative number from reading as a subtraction (CS0075).
                var enumLiteral = member is null
                    ? $"({TypeDisplay.Qualified(type)})({numericText})"
                    : $"{TypeDisplay.Qualified(type)}.{GeneratedSyntax.Identifier(member.Name)}";

                return ("e:" + numericText, enumDisplay, enumLiteral);

            default:
                throw new InvalidOperationException($"Unsupported discriminator kind '{kind}'.");
        }
    }

    private static EquatableArray<string> AncestorsOf(INamedTypeSymbol entity)
    {
        var ancestors = new List<string>();

        for (var current = entity.BaseType; current is not null; current = current.BaseType)
        {
            if (current.SpecialType == SpecialType.System_Object)
            {
                break;
            }

            ancestors.Add(ClrIdentity.KeyOf(current));
        }

        return EquatableArray.From(ancestors);
    }

    /// <summary>
    /// The optional <c>Schema</c>, read like any name (TORP0002, TORP0019) and never parsed. A second
    /// call is TORP0044, whether or not the first one was readable.
    /// </summary>
    private void AddSchema(DslCall root)
    {
        if (_schemaDeclared)
        {
            Report(MappingDiagnostics.MultipleSchemas, root.Call);

            return;
        }

        _schemaDeclared = true;
        _schema = ConstantName(root, TorporNames.NameParameter);
    }

    /// <summary>
    /// The optional <c>Mutable</c> (ADR-0032, Decision 7): a constant <see langword="true"/> or
    /// <see langword="false"/>, or TORP0135. A second call is TORP0135 too, whether or not the first
    /// one was readable, as a second <c>Schema</c> is TORP0044.
    /// </summary>
    private void AddMutable(DslCall root)
    {
        if (_mutableDeclared)
        {
            Report(
                MappingDiagnostics.UnreadableMutable,
                root.Call,
                _entity.Name,
                "it is called more than once; an entity is mutable or not"
            );

            return;
        }

        _mutableDeclared = true;

        var argument = DslArgument.For(root.Call, root.Method, TorporNames.MutableParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is { HasValue: true, Value: bool mutable })
        {
            _mutable = mutable;

            return;
        }

        Report(
            MappingDiagnostics.UnreadableMutable,
            root.Call,
            _entity.Name,
            "its argument is not a compile-time constant true or false"
        );
    }

    /// <summary>
    /// Warns of each collection of an immutable entity that deletes its orphans (TORP0136): the flush
    /// refuses a changed collection of a loaded immutable owner (ADR-0032, Decision 4), so its
    /// orphans can never be deleted. A warning, since the mapping still works.
    /// </summary>
    private void ReportImmutableOrphanDeletion()
    {
        if (_mutable)
        {
            return;
        }

        foreach (var (call, field) in _orphanDeletingCollections)
        {
            Report(MappingDiagnostics.ImmutableOrphanDeletion, call, _entity.Name, field);
        }
    }

    private void AddTable(DslCall root)
    {
        if (ConstantName(root, TorporNames.NameParameter) is { } table)
        {
            _tables.Add(table);
        }
    }

    private void AddField(MemberKind kind, DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        if (FieldTargetOf(root) is { } target)
        {
            AddMember(kind, root, target, modifiers);
        }
    }

    private void AddProperty(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        if (PropertyTargetOf(root, _entity) is { } target)
        {
            AddMember(MemberKind.Property, root, target, modifiers);
        }
    }

    /// <summary>
    /// A <c>Version</c> (ADR-0010, ADR-0016, ADR-0030): a scalar member like a <c>Field</c> or
    /// <c>Property</c>, which dirty checking skips. A counter (no <c>Generated</c>, or <c>Never</c>)
    /// is an <c>int</c>, <c>long</c>, their nullable forms, or a struct (nullable or not) converted
    /// to <c>int</c> or <c>long</c>; a generated one (<c>Always</c>) is a <c>uint</c>, <c>uint?</c>,
    /// or a struct (nullable or not) converted to <c>uint</c> on the column <c>xmin</c>. There is at
    /// most one.
    /// </summary>
    /// <remarks>
    /// At most one version diagnostic per call, in the order of ADR-0030 (Decision 6): TORP0058,
    /// TORP0123, TORP0122, TORP0056, TORP0038, then TORP0057 for a counter. A version reported by any
    /// of them is mapped as the plain member it names, so the generator emits no version code for it,
    /// and TORP0057 skips it.
    /// </remarks>
    private void AddVersion(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        var byName = root.Method.Parameters[0].Type.SpecialType == SpecialType.System_String;

        if ((byName ? FieldTargetOf(root) : PropertyTargetOf(root, _entity)) is not { } target)
        {
            return;
        }

        if (_members.Any(member => member.IsVersion))
        {
            Report(MappingDiagnostics.MultipleVersions, root.Call, target.FieldName);
        }

        // Generated is read here, not by ReadModifiers: it would report it as an unsupported
        // statement, and it could not see the repetition once the calls are removed.
        var generatedCalls = modifiers
            .Where(modifier => modifier.Method.Name == TorporNames.Generated)
            .ToList();

        foreach (var repeated in generatedCalls.Skip(1))
        {
            Report(MappingDiagnostics.RepeatedSetting, repeated.Call, TorporNames.Generated);
        }

        var generation =
            generatedCalls.Count == 0
                ? TorporNames.GenerationNever
                : GenerationOf(generatedCalls[0], target);

        var plainKind = byName ? MemberKind.Field : MemberKind.Property;
        var others = modifiers.Where(modifier => modifier.Method.Name != TorporNames.Generated);

        if (
            AddMemberCore(plainKind, root, target, [.. others], isVersion: true, out var settings)
            is not { } member
        )
        {
            return;
        }

        if (generation is null)
        {
            _diagnosedVersions.Add(member.FieldName);

            return;
        }

        ITypeSymbol stored;

        if (settings.Conversion is not null)
        {
            if (
                !RequireConvertedVersion(
                    root,
                    target,
                    member,
                    settings.ProviderSymbol!,
                    generation.Value
                )
            )
            {
                return;
            }

            stored = settings.ProviderSymbol!;
        }
        else
        {
            stored = UnderlyingOfNullable(target.FieldType) ?? target.FieldType;
        }

        if (generation == TorporNames.GenerationAlways)
        {
            RequireGeneratedVersion(root, target, member, stored);

            return;
        }

        RequireCounterVersion(root, target, member, stored);
    }

    /// <summary>
    /// The <c>VersionGeneration</c> value of a <c>Generated</c> call as an integer; none (reported,
    /// TORP0058) when it is not a compile-time constant or not a defined value.
    /// </summary>
    private int? GenerationOf(DslCall modifier, FieldTarget target)
    {
        var argument = DslArgument.For(
            modifier.Call,
            modifier.Method,
            TorporNames.GenerationParameter
        );

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (
            constant is
            {
                HasValue: true,
                Value: int generation
                    and (TorporNames.GenerationNever or TorporNames.GenerationAlways)
            }
        )
        {
            return generation;
        }

        Report(MappingDiagnostics.GenerationNotConstant, modifier.Call, target.FieldName);

        return null;
    }

    private bool RequireConvertedVersion(
        DslCall root,
        FieldTarget target,
        MemberMap member,
        ITypeSymbol provider,
        int generation
    )
    {
        var underlying = UnderlyingOfNullable(target.FieldType) ?? target.FieldType;

        if (underlying.TypeKind != TypeKind.Struct)
        {
            Report(
                MappingDiagnostics.ConvertedVersionNotStruct,
                root.Call,
                target.FieldName,
                TypeDisplay.Readable(target.FieldType)
            );

            _diagnosedVersions.Add(member.FieldName);

            return false;
        }

        if (IsNullableValue(provider))
        {
            // TORP0025 was already reported by Converted.
            _diagnosedVersions.Add(member.FieldName);

            return false;
        }

        var validProvider =
            generation == TorporNames.GenerationAlways
                ? provider.SpecialType == SpecialType.System_UInt32
                : provider.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64;

        if (!validProvider)
        {
            Report(
                MappingDiagnostics.InvalidVersionConverterProvider,
                root.Call,
                target.FieldName,
                TypeDisplay.Readable(provider)
            );

            _diagnosedVersions.Add(member.FieldName);

            return false;
        }

        return true;
    }

    private void RequireGeneratedVersion(
        DslCall root,
        FieldTarget target,
        MemberMap member,
        ITypeSymbol stored
    )
    {
        var column = member.Columns[0];

        if (
            stored.SpecialType == SpecialType.System_UInt32
            && column.ColumnName == GeneratedVersionColumn
        )
        {
            _members[_members.IndexOf(member)] = member with { Kind = MemberKind.GeneratedVersion };

            return;
        }

        Report(
            MappingDiagnostics.InvalidGeneratedVersion,
            root.Call,
            target.FieldName,
            TypeDisplay.Readable(target.FieldType),
            column.ColumnName
        );

        _diagnosedVersions.Add(member.FieldName);
    }

    private void RequireCounterVersion(
        DslCall root,
        FieldTarget target,
        MemberMap member,
        ITypeSymbol stored
    )
    {
        if (stored.SpecialType is not (SpecialType.System_Int32 or SpecialType.System_Int64))
        {
            Report(
                MappingDiagnostics.InvalidVersion,
                root.Call,
                target.FieldName,
                TypeDisplay.Readable(target.FieldType)
            );

            _diagnosedVersions.Add(member.FieldName);

            return;
        }

        var index = _members.IndexOf(member);

        _members[index] = member with { Kind = MemberKind.Version };
    }

    /// <summary>Maps a single-column member, or reports why it is refused and returns null.</summary>
    private MemberMap? AddMember(
        MemberKind kind,
        DslCall root,
        FieldTarget target,
        IReadOnlyList<DslCall> modifiers
    ) => AddMemberCore(kind, root, target, modifiers, isVersion: false, out _);

    private MemberMap? AddMemberCore(
        MemberKind kind,
        DslCall root,
        FieldTarget target,
        IReadOnlyList<DslCall> modifiers,
        bool isVersion,
        out ColumnSettings settings
    )
    {
        if (!AcceptsMemberName(root.Call, target.Name, target.NamedAfter))
        {
            settings = ColumnSettings.Defaults;

            return null;
        }

        RequireVisible(target.FieldType, root.Call);
        RequireKnownNullability(target, root.Call);

        var isIdentifier = kind == MemberKind.Id;
        var read = isIdentifier ? IdentifierTarget(target) : target;

        if (isIdentifier)
        {
            RequireValidIdentifier(read, root.Call);
            _idType = read.FieldType.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        }

        settings = ReadModifiers(
            modifiers,
            read,
            allowDeclaredOn: true,
            allowJsonb: !isVersion && kind is MemberKind.Field or MemberKind.Property,
            root.Call,
            allowEnumDefault: !isVersion
        );

        // Versions are never dirty-checked, and MatchesRowVersion compares them in their primitive
        // provider type (`ToProvider(member) == value`), never via EqualityComparer<T>.Default;
        // a column whose snapshot is not the field's own value (a JSON document) never boxes it either.
        if (!isVersion && !isIdentifier && settings.Conversion?.SnapshotType is null)
        {
            RequireUnboxedComparison(read.FieldType, root.Call);
        }

        var columnName = settings.Column
            ?? (kind == MemberKind.Tenant ? "tenant_id" : ColumnNaming.ColumnName(read.Name));
        var column = Column(read, columnName, settings);

        var declaring = settings.DeclaringType ?? _entity;

        var member = new MemberMap(
            kind,
            target.Name,
            TypeDisplay.Qualified(declaring),
            target.FieldName,
            column.FieldType,
            column.FieldTypeDisplay,
            EquatableArray.From([column])
        );

        _members.Add(member);
        UseField(declaring, target.FieldName, target.FieldType);

        return member;
    }

    private void AddTenant(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        var byName = root.Method.Parameters[0].Type.SpecialType == SpecialType.System_String;

        if ((byName ? FieldTargetOf(root) : PropertyTargetOf(root, _entity)) is not { } target)
        {
            return;
        }

        if (_members.Any(member => member.IsTenant))
        {
            Report(MappingDiagnostics.MultipleTenants, root.Call, target.FieldName);
        }

        // A member that AddMember refused was reported there and has no column to judge: saying
        // that its tenant type is invalid too would be a second diagnostic for one mistake.
        if (AddMember(MemberKind.Tenant, root, target, modifiers) is not { } member)
        {
            return;
        }

        var isGuid = TypeDisplay.Qualified(target.FieldType) == "global::System.Guid";
        var isValueObject =
            !ProviderTypes.Contains(target.FieldType)
            && IsEquatableToItself(target.FieldType)
            && (target.FieldType is not INamedTypeSymbol { IsValueType: true, IsReadOnly: false });

        if (
            NonNullableDomainOf(target.FieldType) is not null
            || member.Columns[0].ProviderType != "global::System.Guid"
            || (!isGuid && !(isValueObject && member.Columns[0].Conversion is not null))
        )
        {
            Report(MappingDiagnostics.InvalidTenant, root.Call, target.FieldName);
        }
    }

    /// <summary>
    /// A <c>ManyToOne&lt;TTarget, TId&gt;</c> (ADR-0008): one foreign key column whose type, converter
    /// and getter come from the target's identifier, which only the resolution step can see.
    /// </summary>
    private void AddReference(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        if (ReferenceFieldOf(root) is not { } written)
        {
            return;
        }

        var target = written.FieldType;

        var id = root
            .Method.TypeArguments[1]
            .WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        RequireVisible(target, root.Call);
        RequireVisible(id, root.Call);
        RequireKnownNullability(written, root.Call);

        var settings = ReadModifiers(
            modifiers,
            written,
            allowDeclaredOn: false,
            allowJsonb: false,
            root.Call
        );

        var isKeyOnly = modifiers.Any(modifier => modifier.Method.Name == TorporNames.KeyOnly);

        if (
            modifiers.Any(modifier => modifier.Method.Name == TorporNames.Column)
            && modifiers.Any(modifier => modifier.Method.Name == TorporNames.Columns)
        )
        {
            Report(MappingDiagnostics.ColumnAndColumns, root.Call, written.FieldName);

            return;
        }

        var isNullable = target.NullableAnnotation != NullableAnnotation.NotAnnotated;

        var columnNames = settings.ColumnNames
            ?? [settings.Column ?? ColumnNaming.ColumnName(written.Name) + "_id"];

        // A composite key's placeholders get distinct names until the resolution names them after the
        // leaves of the target's key.
        var keys = columnNames
            .Select(
                (name, index) =>
                    KeyColumnOf(
                        columnNames.Count > 1
                            ? written with
                            {
                                Name = written.Name + index,
                            }
                            : written,
                        id,
                        isNullable,
                        name
                    )
            )
            .ToList();

        var reference = ReferenceOf(root, target, id, isNullable, isKeyOnly);

        if (columnNames.Count > 1)
        {
            reference = reference with { KeyColumns = EquatableArray.From(columnNames) };
        }

        _members.Add(ReferenceMember(written, keys, reference));

        if (ReadsFieldUse)
        {
            UseField(
                _entity,
                written.FieldName,
                ReferenceFieldType(target, id, isNullable, isKeyOnly)
            );
        }
    }

    /// <summary>
    /// The type the generated accessor gives the field of a reference (ADR-0022): the key, nullable
    /// when the target is, for a key-only member; otherwise the assembly's reference type over the
    /// target and the key. None when the assembly declares no reference type the generator accepts.
    /// Keep in step with <c>ReferenceMemberWriter</c> (<c>KeyFieldType</c> and the reference states'
    /// closed type), which declares those accessors.
    /// </summary>
    private ITypeSymbol? ReferenceFieldType(
        ITypeSymbol target,
        ITypeSymbol id,
        bool isNullable,
        bool isKeyOnly
    )
    {
        if (isKeyOnly)
        {
            return isNullable && id.IsValueType
                ? _model.Compilation.GetSpecialType(SpecialType.System_Nullable_T).Construct(id)
                : id;
        }

        return _referenceType?.Construct(
            target.WithNullableAnnotation(NullableAnnotation.NotAnnotated),
            id
        );
    }

    /// <summary>
    /// A <c>OneToMany&lt;TChild&gt;</c> (ADR-0009): a collection with no column, whose rows are the
    /// child's. The child's mapping completes it (TORP0033, TORP0035) once every mapping is read.
    /// </summary>
    private void AddCollection(DslCall root, IReadOnlyList<DslCall> modifiers)
    {
        if (CollectionNameOf(root) is not { } named)
        {
            return;
        }

        var (name, fieldName) = named;

        var child = root
            .Method.TypeArguments[0]
            .WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        RequireVisible(child, root.Call);
        ReportRepeatedSettings(modifiers);

        var inverse = (string?)null;
        var inverseAttempted = false;
        var key = (IReadOnlyList<string>?)null;
        var keyAttempted = false;
        var cascade = 0;
        var cascadeDeclared = false;
        var batchSize = 1;
        var optimisticLock = true;

        foreach (var modifier in modifiers)
        {
            switch (modifier.Method.Name)
            {
                case TorporNames.Inverse:
                    inverseAttempted = true;
                    inverse = ConstantName(modifier, TorporNames.ChildFieldParameter);

                    break;

                case TorporNames.Key:
                    keyAttempted = true;
                    key = ColumnNamesOf(modifier);

                    break;

                case TorporNames.Cascade:
                    cascadeDeclared = true;
                    cascade = CascadeOf(modifier, fieldName) ?? cascade;

                    break;

                case TorporNames.BatchSize:
                    batchSize = BatchSizeOf(modifier, fieldName) ?? batchSize;

                    break;

                case TorporNames.OptimisticLock:
                    optimisticLock = OptimisticLockOf(modifier, fieldName) ?? optimisticLock;

                    break;

                default:
                    Report(
                        MappingDiagnostics.UnsupportedStatement,
                        modifier.Call,
                        modifier.Call.ToString()
                    );

                    break;
            }
        }

        if (!inverseAttempted && !keyAttempted)
        {
            Report(MappingDiagnostics.CollectionWithoutInverse, root.Call, fieldName);
        }

        if (inverseAttempted && keyAttempted)
        {
            Report(MappingDiagnostics.CollectionKeyAndInverse, root.Call, fieldName);
        }

        if (
            keyAttempted
            && !inverseAttempted
            && !(cascadeDeclared && cascade == CascadeFlags.Owning)
        )
        {
            Report(MappingDiagnostics.CollectionKeyCascade, root.Call, fieldName);
        }

        if ((cascade & CascadeFlags.DeleteOrphans) != 0)
        {
            _orphanDeletingCollections.Add((root.Call, fieldName));
        }

        if ((inverse is null && key is null) || HasBlockingDiagnostics)
        {
            return;
        }

        _collections.Add(
            new CollectionMap(
                _collections.Count,
                name,
                fieldName,
                TypeDisplay.Qualified(child),
                ClrIdentity.KeyOf(child),
                TypeDisplay.Readable(child),
                inverse,
                cascade,
                SourceSpan.Of(root.Call),
                batchSize,
                ChildIsPublic: PublicType(child),
                KeyColumns: key is null ? default : EquatableArray.From(key),
                OptimisticLock: optimisticLock
            )
        );

        UseCollectionField(fieldName, child);
    }

    private void UseCollectionField(string fieldName, ITypeSymbol member)
    {
        if (ReadsFieldUse)
        {
            UseField(
                _entity,
                fieldName,
                _model
                    .Compilation.GetTypeByMetadataName(CollectionFieldType.MetadataName)
                    ?.Construct(member)
            );
        }
    }

    /// <summary>The member name and the field of a collection; none (reported) when they cannot be named.</summary>
    private (string Name, string FieldName)? CollectionNameOf(DslCall root)
    {
        if (ConstantName(root, TorporNames.FieldParameter) is not { } fieldName)
        {
            return null;
        }

        var name = GeneratedMemberNames.Of(fieldName);

        if (!_memberNames.AcceptsCollection(name))
        {
            Report(MappingDiagnostics.InvalidMemberName, root.Call, name, fieldName);

            return null;
        }

        return (name, fieldName);
    }

    /// <summary>
    /// The flags of a <c>Cascade</c> call as an integer; none (reported, TORP0036) when it is not a
    /// compile-time constant or holds bits no style defines.
    /// </summary>
    private int? CascadeOf(DslCall modifier, string collection)
    {
        var argument = DslArgument.For(modifier.Call, modifier.Method, TorporNames.StylesParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (
            constant is { HasValue: true, Value: int styles }
            && (styles & ~CascadeFlags.Defined) == 0
        )
        {
            return styles;
        }

        Report(MappingDiagnostics.CollectionCascadeNotConstant, modifier.Call, collection);

        return null;
    }

    /// <summary>The flag of an <c>OptimisticLock</c> call; none (reported, TORP0101) when it is not a compile-time constant.</summary>
    private bool? OptimisticLockOf(DslCall modifier, string collection)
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

        Report(MappingDiagnostics.CollectionOptimisticLockNotConstant, modifier.Call, collection);

        return null;
    }

    /// <summary>The size of a <c>BatchSize</c> call; none (reported, TORP0059) when it is not a constant of at least 1.</summary>
    private int? BatchSizeOf(DslCall modifier, string collection)
    {
        var argument = DslArgument.For(modifier.Call, modifier.Method, TorporNames.SizeParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is { HasValue: true, Value: int size and >= 1 })
        {
            return size;
        }

        Report(MappingDiagnostics.BatchSizeNotConstant, modifier.Call, collection);

        return null;
    }

    /// <summary>Reports (TORP0037) collections that name the same back-reference of the same child: they would load the same rows.</summary>
    private void ReportSharedInverses(ClassDeclarationSyntax declaration)
    {
        var shared = _collections
            .Where(collection => collection.InverseField is not null)
            .GroupBy(collection => (collection.ChildIdentity, collection.InverseField))
            .Where(group => group.Count() > 1);

        foreach (var group in shared)
        {
            var first = group.First();
            var names = string.Join(", ", group.Select(collection => $"'{collection.FieldName}'"));

            Report(
                MappingDiagnostics.CollectionsShareInverse,
                declaration.Identifier,
                names,
                first.InverseField!,
                first.ChildDisplay
            );
        }
    }

    /// <summary>The field a <c>ManyToOne</c> names, typed by its target; none when it cannot be named.</summary>
    private FieldTarget? ReferenceFieldOf(DslCall root)
    {
        if (ConstantName(root, TorporNames.FieldParameter) is not { } fieldName)
        {
            return null;
        }

        var name = GeneratedMemberNames.Of(fieldName);

        return AcceptsMemberName(root.Call, name, fieldName)
            ? new FieldTarget(ColumnSource.Field, name, fieldName, root.Method.TypeArguments[0])
            : null;
    }

    /// <summary>
    /// The foreign key as a placeholder column, nullable as the reference is: its type, converter and
    /// getter are the target's identifier's, which the resolution step completes.
    /// </summary>
    private static MappedColumn KeyColumnOf(
        FieldTarget written,
        ITypeSymbol id,
        bool isNullable,
        string columnName
    ) =>
        new(
            ColumnSource.Field,
            written.Name,
            written.FieldName,
            TypeDisplay.Qualified(id) + "?",
            TypeDisplay.Readable(written.FieldType),
            TypeDisplay.Qualified(id),
            isNullable ? NullHandling.ReadAsNull : NullHandling.Reject,
            columnName,
            null,
            TypedGetter.None,
            PublicType(id),
            id.SpecialType == SpecialType.System_String,
            EnumConstant.Of(id)
        );

    /// <summary>
    /// What the mapping knows about the reference: its target and identifier, and the index that
    /// is both its place among the entity's references and the index of its descriptor.
    /// </summary>
    private ReferenceMap ReferenceOf(
        DslCall root,
        ITypeSymbol target,
        ITypeSymbol id,
        bool isNullable,
        bool isKeyOnly
    )
    {
        var notNull = target.WithNullableAnnotation(NullableAnnotation.NotAnnotated);

        return new ReferenceMap(
            _members.Count(member => member.IsReference),
            TypeDisplay.Qualified(notNull),
            ClrIdentity.KeyOf(notNull),
            TypeDisplay.Readable(notNull),
            TypeDisplay.Qualified(id),
            ClrIdentity.KeyOf(id),
            TypeDisplay.Readable(id),
            id.IsValueType,
            isNullable,
            PublicType(notNull),
            isKeyOnly,
            isKeyOnly ? null : new ReferenceFacts(FactsOf(notNull), FactsOf(id)),
            SourceSpan.Of(root.Call)
        );
    }

    private MemberMap ReferenceMember(
        FieldTarget written,
        List<MappedColumn> keys,
        ReferenceMap reference
    ) =>
        new(
            MemberKind.Reference,
            written.Name,
            TypeDisplay.Qualified(_entity),
            written.FieldName,
            keys[0].FieldType,
            keys[0].FieldTypeDisplay,
            EquatableArray.From(keys),
            false,
            reference
        );

    /// <summary>
    /// What the constraints of the domain's reference type need to know of a type, recorded as strings
    /// (ADR-0022, Decision 2): the resolution decides them against the reference type of the assembly,
    /// which the reader never looks at, so an edit of that declaration re-runs the resolution alone.
    /// </summary>
    private static TypeFacts FactsOf(ITypeSymbol type)
    {
        var implemented = type.AllInterfaces.Select(TypeDisplay.Identity).ToList();

        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            implemented.Add(TypeDisplay.Identity(current));
        }

        return new TypeFacts(
            TypeDisplay.Identity(type),
            type.IsValueType,
            type.IsUnmanagedType,
            type.IsValueType
                || type is INamedTypeSymbol named
                    && !named.IsAbstract
                    && named.InstanceConstructors.Any(constructor =>
                        constructor.DeclaredAccessibility == Accessibility.Public
                        && constructor.Parameters.Length == 0
                    ),
            EquatableArray.From(implemented)
        );
    }

    private void AddComponent(DslCall root, bool identity = false)
    {
        var (call, method) = root;

        var target =
            identity && method.Parameters[0].Name == TorporNames.PropertyParameter
                ? PropertyTargetOf(root, _entity)
                : FieldTargetOf(root);

        if (target is null)
        {
            return;
        }

        var map = DslArgument.For(call, method, TorporNames.MapParameter);

        if (DslLambda.Of(map) is not { } lambda)
        {
            Report(
                MappingDiagnostics.UnsupportedStatement,
                call,
                "component columns must be declared in a single-parameter lambda"
            );

            return;
        }

        var componentType = method.TypeArguments[0];

        if (
            componentType is not INamedTypeSymbol component
            || !IsEquatableStruct(component)
            || (identity && !component.IsReadOnly)
        )
        {
            Report(
                identity
                    ? MappingDiagnostics.InvalidComponentIdentifier
                    : MappingDiagnostics.InvalidComponent,
                call,
                componentType.ToDisplayString()
            );

            return;
        }

        var fieldName = target.FieldName;
        var name = target.Name;

        if (!AcceptsMemberName(call, name, fieldName))
        {
            return;
        }

        RequireVisible(component, call);

        var fields = new ComponentFields(component);
        var errorsBefore = _blockingCount;

        var leaves = ExpressionsOf(lambda.ExpressionBody, lambda.Block)
            .Select(expression => ReadComponentColumn(expression, component, fields, name))
            .OfType<ComponentColumn>()
            .ToList();

        var columns = leaves.Select(leaf => leaf.Column).ToList();

        // A failed column call was already reported; "maps no column" or "leaves fields unmapped"
        // would only repeat it.
        if (_blockingCount > errorsBefore)
        {
            return;
        }

        if (columns.Count == 0)
        {
            Report(MappingDiagnostics.InvalidComponent, call, component.ToDisplayString());

            return;
        }

        ReportUnmappedFields(call, component, fields, columns);

        if (identity)
        {
            _idType = component;

            foreach (
                var column in columns.Where(column =>
                    column.NullHandling == NullHandling.ReadAsNull
                )
            )
            {
                Report(MappingDiagnostics.NullableIdentifierLeaf, call, column.Name);
            }
        }

        _members.Add(
            new MemberMap(
                identity ? MemberKind.ComponentId : MemberKind.Component,
                name,
                TypeDisplay.Qualified(_entity),
                fieldName,
                TypeDisplay.Qualified(component),
                TypeDisplay.Readable(component),
                EquatableArray.From(columns),
                ProviderTypes.Contains(component),
                TypeIsPublic: PublicType(component)
            )
        );

        UseField(_entity, fieldName, component);

        foreach (var leaf in leaves)
        {
            UseField(leaf.Field);
        }
    }

    private ComponentColumn? ReadComponentColumn(
        ExpressionSyntax expression,
        INamedTypeSymbol component,
        ComponentFields fields,
        string ownerName
    )
    {
        if (!TryReadChain(expression, TorporNames.IsComponentMapping, out var chain))
        {
            return null;
        }

        var root = chain.Root;

        if (ComponentTargetOf(root, component, fields) is not ({ } target, { } field))
        {
            return null;
        }

        RequireVisible(target.FieldType, root.Call);
        RequireKnownNullability(target, root.Call);

        var settings = ReadModifiers(
            chain.Modifiers,
            target,
            allowDeclaredOn: false,
            allowJsonb: false,
            root.Call
        );
        var columnName = settings.Column ?? ColumnNaming.ColumnName(ownerName + target.Name);

        return new ComponentColumn(Column(target, columnName, settings), field);
    }

    /// <summary>
    /// The field a component column is read into, checked against the struct's fields, nullable
    /// annotations included, typed as the real field, and that field. Its own name is not checked: only the accessor it gets
    /// (<see cref="MemberMap.AccessorOf"/>) must be usable.
    /// </summary>
    private (FieldTarget Target, IFieldSymbol Field)? ComponentTargetOf(
        DslCall root,
        INamedTypeSymbol component,
        ComponentFields fields
    )
    {
        var target = root.Method.Name switch
        {
            TorporNames.Field => FieldTargetOf(root),
            TorporNames.Property => PropertyTargetOf(root, component),
            _ => null,
        };

        if (target is null)
        {
            return null;
        }

        var field = fields.Find(target.FieldName, target.FieldType);

        if (field is not null && ComponentFields.NullabilityAgrees(field.Type, target.FieldType))
        {
            // Hydration follows the real field, so an oblivious mapping cannot let NULL into a
            // non-nullable field; only an oblivious real field keeps the mapping's annotation.
            var typed =
                field.Type.NullableAnnotation == NullableAnnotation.None
                    ? target
                    : target with
                    {
                        FieldType = field.Type,
                    };

            return (typed, field);
        }

        Report(
            MappingDiagnostics.ComponentFieldMismatch,
            root.Call,
            TypeDisplay.Readable(component),
            target.Description,
            TypeDisplay.Readable(target.FieldType),
            field is null
                ? ""
                : $"; the field is declared '{TypeDisplay.Readable(field.Type)}' and nullability must match"
        );

        return null;
    }

    /// <summary>The field named by <c>Id&lt;T&gt;(field)</c> or <c>Field&lt;T&gt;(field)</c>.</summary>
    private FieldTarget? FieldTargetOf(DslCall root) =>
        ConstantName(root, TorporNames.FieldParameter) is { } fieldName
            ? new FieldTarget(
                ColumnSource.Field,
                GeneratedMemberNames.Of(fieldName),
                fieldName,
                root.Method.TypeArguments[0]
            )
            : null;

    /// <summary>The backing field of the auto-property selected by <c>Property(x =&gt; x.P)</c>.</summary>
    private FieldTarget? PropertyTargetOf(DslCall root, INamedTypeSymbol owner) =>
        SelectedProperty(root, owner) is { } property
            ? new FieldTarget(
                ColumnSource.Property,
                GeneratedMemberNames.Of(property.Name),
                BackingFields.BackingField(property.Name),
                property.Type
            )
            : null;

    /// <summary>Whether the generated code can use a member name; reports it when not.</summary>
    private bool AcceptsMemberName(InvocationExpressionSyntax call, string name, string namedAfter)
    {
        if (_memberNames.Accepts(name))
        {
            return true;
        }

        Report(MappingDiagnostics.InvalidMemberName, call, name, namedAfter);

        return false;
    }

    private bool TryReadChain(
        ExpressionSyntax expression,
        Func<INamedTypeSymbol, bool> isRoot,
        out DslChain chain,
        bool reportUnsupported = true
    )
    {
        var modifiers = new List<DslCall>();
        var current = expression;

        while (current is InvocationExpressionSyntax call && BoundMethod(call) is { } method)
        {
            if (TorporNames.IsColumnModifier(method.ContainingType))
            {
                modifiers.Insert(0, new DslCall(call, method));
                current = (call.Expression as MemberAccessExpressionSyntax)?.Expression;

                continue;
            }

            if (isRoot(method.ContainingType))
            {
                chain = new DslChain(new DslCall(call, method), modifiers);

                return true;
            }

            break;
        }

        if (reportUnsupported)
        {
            Report(MappingDiagnostics.UnsupportedStatement, expression, expression.ToString());
        }

        chain = default;

        return false;
    }

    /// <summary>
    /// The method a DSL call binds to. A call that fails only overload resolution (for example a
    /// converter violating the generic constraint, such as the instance <c>ConvertedBy</c> on a
    /// <c>Guid?</c> field) still has one candidate, which lets the reader report the DSL rule
    /// instead of an unsupported statement. A candidate with unresolved type arguments is not trusted,
    /// and neither is a call that omits its own type argument (<c>Field&lt;&gt;("_x")</c>), which binds
    /// over an error type.
    /// </summary>
    private IMethodSymbol? BoundMethod(InvocationExpressionSyntax call)
    {
        var info = _model.GetSymbolInfo(call, _cancellation);

        if (info.Symbol is IMethodSymbol bound)
        {
            return OmitsItsTypeArgument(call) ? null : bound;
        }

        // The metadata argument of AsJsonb is a generated member the generator cannot see, so its type
        // is an error and two overloads fit equally (a nullable struct field): either one names the
        // call, because the reader takes nothing else from it.
        if (AsJsonbCandidate(info) is { } asJsonb)
        {
            return asJsonb;
        }

        // A modifier after such an AsJsonb has a receiver of error type too, so it does not bind.
        // AsJsonb returns the column mapping it is called on, so the modifier binds as it would on
        // that receiver: the same chain without its AsJsonb calls, bound speculatively in place.
        if (info.Symbol is null && WithoutAsJsonb(call) is { } stripped)
        {
            info = _model.GetSpeculativeSymbolInfo(
                call.SpanStart,
                stripped,
                SpeculativeBindingOption.BindAsExpression
            );

            if (info.Symbol is IMethodSymbol speculative)
            {
                return speculative;
            }
        }

        var isSingleCandidate =
            info.CandidateReason == CandidateReason.OverloadResolutionFailure
            && info.CandidateSymbols.Length == 1;

        return
            isSingleCandidate
            && info.CandidateSymbols[0] is IMethodSymbol candidate
            && candidate.TypeArguments.All(IsResolved)
            ? candidate
            : null;
    }

    /// <summary>
    /// The call with every <c>AsJsonb</c> of its receiver chain replaced by that call's own
    /// receiver; null when the chain has none. The reader still reads each <c>AsJsonb</c> from the
    /// original syntax: the copy only binds the modifiers after it.
    /// </summary>
    private static InvocationExpressionSyntax? WithoutAsJsonb(InvocationExpressionSyntax call)
    {
        var asJsonbCalls = new List<InvocationExpressionSyntax>();
        var current = (call.Expression as MemberAccessExpressionSyntax)?.Expression;

        while (
            current
                is InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax access
                } receiver
        )
        {
            if (access.Name.Identifier.ValueText == JsonbStorageReader.AsJsonb)
            {
                asJsonbCalls.Add(receiver);
            }

            current = access.Expression;
        }

        return asJsonbCalls.Count == 0
            ? null
            : call.ReplaceNodes(asJsonbCalls, (_, rewritten) =>
                ((MemberAccessExpressionSyntax)rewritten.Expression).Expression
            );
    }

    /// <summary>
    /// Whether the call's own generic name omits a type argument. Only its own name: an argument of the
    /// chain, such as C# 14's <c>nameof(List&lt;&gt;)</c>, is another expression.
    /// </summary>
    private static bool OmitsItsTypeArgument(InvocationExpressionSyntax call) =>
        call.Expression switch
        {
            GenericNameSyntax name => name,
            MemberAccessExpressionSyntax { Name: GenericNameSyntax name } => name,
            _ => null,
        }
            is { } generic
        && generic.TypeArgumentList.Arguments.Any(argument =>
            argument is OmittedTypeArgumentSyntax
        );

    private static IMethodSymbol? AsJsonbCandidate(SymbolInfo info)
    {
        var isAsJsonb =
            info.CandidateSymbols.Length > 0
            && info.CandidateSymbols.All(candidate =>
                candidate is IMethodSymbol { Name: JsonbStorageReader.AsJsonb } method
                && TorporNames.IsJsonbColumnMapping(method.ContainingType)
            );

        return isAsJsonb ? (IMethodSymbol)info.CandidateSymbols[0] : null;
    }

    private static bool IsResolved(ITypeSymbol type) =>
        type is not (ITypeParameterSymbol or IErrorTypeSymbol);

    private ColumnSettings ReadModifiers(
        IReadOnlyList<DslCall> modifiers,
        FieldTarget target,
        bool allowDeclaredOn,
        bool allowJsonb,
        SyntaxNode at,
        bool allowEnumDefault = true
    )
    {
        ReportRepeatedSettings(modifiers);

        var settings = modifiers.Aggregate(ColumnSettings.Defaults, (settings, modifier) =>
            ApplyModifier(settings, modifier, target, allowDeclaredOn, allowJsonb)
        );

        return allowEnumDefault ? WithEnumDefault(settings, target, at) : settings;
    }

    /// <summary>
    /// An enum column that names no storage and no converter is stored as an integer (ADR-0021,
    /// NHibernate's default). A column whose storage call was refused is not given one on top.
    /// </summary>
    private ColumnSettings WithEnumDefault(
        ColumnSettings settings,
        FieldTarget target,
        SyntaxNode at
    )
    {
        if (
            settings.Conversion is not null
            || settings.StorageMethod is not null
            || EnumStorageReader.EnumOf(target.FieldType) is not { } enumType
        )
        {
            return settings;
        }

        return _enums.Default(enumType, at) is { } conversion
            ? WithEnumConversion(settings, conversion, enumType)
            : settings;
    }

    private static ColumnSettings WithEnumConversion(
        ColumnSettings settings,
        ColumnConversion conversion,
        INamedTypeSymbol enumType
    ) =>
        settings with
        {
            Conversion = conversion,
            ProviderGetter = ColumnConversionRules.EnumGetter(conversion.Provider),
            ValueIsPublic = PublicType(enumType),
            ProviderIsText = false,
        };

    private ColumnSettings EnumStored(ColumnSettings settings, DslCall modifier, FieldTarget target)
    {
        var (call, method) = modifier;

        if (EnumStorageReader.EnumOf(target.FieldType) is not { } enumType)
        {
            Report(MappingDiagnostics.UnsupportedStatement, call, call.ToString());

            return settings;
        }

        if (settings.StorageMethod is { } previous)
        {
            // The same method twice is TORP0013's; a different one is a second storage.
            if (previous != method.Name)
            {
                Report(MappingDiagnostics.ConflictingEnumStorage, call, target.Description);
            }

            return settings;
        }

        var marked = settings with { StorageMethod = method.Name };

        if (settings.Conversion is not null)
        {
            Report(MappingDiagnostics.ConflictingEnumStorage, call, target.Description);

            return marked;
        }

        return _enums.Read(call, method, enumType) is { } conversion
            ? WithEnumConversion(marked, conversion, enumType)
            : marked;
    }

    private void ReportRepeatedSettings(IReadOnlyList<DslCall> modifiers)
    {
        var repeated = modifiers
            .GroupBy(modifier => modifier.Method.Name)
            .SelectMany(group => group.Skip(1));

        foreach (var (call, method) in repeated)
        {
            Report(MappingDiagnostics.RepeatedSetting, call, method.Name);
        }
    }

    private ColumnSettings ApplyModifier(
        ColumnSettings settings,
        DslCall modifier,
        FieldTarget target,
        bool allowDeclaredOn,
        bool allowJsonb
    )
    {
        var (call, method) = modifier;

        switch (method.Name)
        {
            case TorporNames.Column:
                return settings with { Column = ConstantName(modifier, TorporNames.NameParameter) };

            case TorporNames.Columns:
                return settings with { ColumnNames = ColumnNamesOf(modifier) };

            case TorporNames.ConvertedBy:
                return Converted(settings, modifier, target);

            case EnumStorageReader.AsInteger:
            case EnumStorageReader.AsString:
            case EnumStorageReader.AsNativeEnum:
                return EnumStored(settings, modifier, target);

            case JsonbStorageReader.AsJsonb:
                return Jsonb(settings, modifier, target, allowJsonb);

            // Read by AddReference, which needs it before the reference type is looked for.
            case TorporNames.KeyOnly when !allowDeclaredOn:
                return settings;

            case TorporNames.DeclaredOn when allowDeclaredOn:
                return settings with
                {
                    DeclaringType = DeclaringTypeOf(call, method.TypeArguments[0]),
                };

            default:
                Report(MappingDiagnostics.UnsupportedStatement, call, call.ToString());

                return settings;
        }
    }

    private ColumnSettings Converted(
        ColumnSettings settings,
        DslCall convertedBy,
        FieldTarget target
    )
    {
        if (settings.StorageMethod == JsonbStorageReader.AsJsonb)
        {
            Report(
                MappingDiagnostics.UnsupportedJsonbStorage,
                convertedBy.Call,
                target.Description,
                JsonbStorageReader.WithConverter
            );

            return settings;
        }

        if (settings.StorageMethod is not null)
        {
            Report(MappingDiagnostics.ConflictingEnumStorage, convertedBy.Call, target.Description);

            return settings;
        }

        var (converter, domain, provider) = ConversionTypesOf(convertedBy, target.FieldType);

        RequireVisible(converter, convertedBy.Call);
        RequireVisible(provider, convertedBy.Call);
        RequireLiftedForNullable(convertedBy, target);
        RequireNonNullableProvider(convertedBy, converter, provider);

        var conversion = new ConverterConversion(
            TypeDisplay.Qualified(converter),
            TypeDisplay.Qualified(domain),
            TypeDisplay.Qualified(provider),
            RegistrationOf(domain)
        );

        return settings with
        {
            Conversion = conversion,
            ProviderGetter = TypedGetters.Of(provider),
            ValueIsPublic = PublicType(domain),
            ProviderIsText = provider.SpecialType == SpecialType.System_String,
            ProviderSymbol = provider,
        };
    }

    /// <summary>
    /// <c>AsJsonb</c> (ADR-0027): the document type is the field's, without its nullability, and the
    /// metadata is read from syntax. A refused call leaves the settings as they were; its diagnostic
    /// is an error, so the mapping is rejected whole.
    /// </summary>
    private ColumnSettings Jsonb(
        ColumnSettings settings,
        DslCall asJsonb,
        FieldTarget target,
        bool allowed
    )
    {
        // The same call twice is TORP0013's, which ReportRepeatedSettings raises.
        if (settings.StorageMethod == JsonbStorageReader.AsJsonb)
        {
            return settings;
        }

        var document = JsonbStorageReader.DocumentOf(target.FieldType);

        var refusal = JsonbStorageReader.RefusalOf(
            document,
            allowed,
            settings.StorageMethod,
            hasConverter: settings.Conversion is not null
        );

        if (refusal is not null)
        {
            Report(
                MappingDiagnostics.UnsupportedJsonbStorage,
                asJsonb.Call,
                target.Description,
                refusal
            );

            return settings;
        }

        // The document is the field's type, whose visibility AddMember has checked already.
        var marked = settings with { StorageMethod = JsonbStorageReader.AsJsonb };

        if (
            _documents.Read(asJsonb.Call, document, target.Description, target.Name)
            is not { } conversion
        )
        {
            return marked;
        }

        return marked with
        {
            Conversion = conversion,
            ProviderGetter = TypedGetter.String,
            ValueIsPublic = PublicType(document) && conversion.AllExposedTypesArePublic,
            ProviderIsText = false,
        };
    }

    /// <summary>
    /// How <c>AddTo</c> registers a converter's domain type: keyed by that type, not by the field's,
    /// so a lifted <c>OrderId?</c> field registers <c>OrderId</c>; never a provider type, and never a
    /// <c>Nullable&lt;X&gt;</c>, which the catalog cannot register (its constraints exclude it).
    /// </summary>
    /// <remarks>
    /// A <c>Nullable&lt;X&gt;</c> domain only comes from the instance <c>ConvertedBy</c> on a nullable
    /// field, which TORP0021 rejects before anything is generated; skipping it here keeps
    /// <c>AddTo</c> valid even if a future path lets one through.
    /// </remarks>
    private static DomainRegistration RegistrationOf(ITypeSymbol domain) =>
        ColumnConversionRules.RegistrationOf(domain);

    private static bool IsNullableValue(ITypeSymbol type) =>
        ColumnConversionRules.IsNullableValue(type);

    /// <summary>
    /// The converter, the domain type and the provider type of one <c>ConvertedBy</c>. The lifted
    /// extension names the domain itself, without the field's nullability; the instance form takes
    /// it from the interface the converter implements.
    /// </summary>
    private static (
        ITypeSymbol Converter,
        ITypeSymbol Domain,
        ITypeSymbol Provider
    ) ConversionTypesOf(DslCall convertedBy, ITypeSymbol fieldType)
    {
        var arguments = convertedBy.Method.TypeArguments;

        if (TorporNames.IsNullableColumnConversion(convertedBy.Method.ContainingType))
        {
            return (arguments[0], arguments[1], arguments[2]);
        }

        var domain = DeclaredDomain(arguments[0], arguments[1], fieldType) ?? fieldType;

        return (arguments[0], domain, arguments[1]);
    }

    /// <summary>
    /// Reports (TORP0021) the instance <c>ConvertedBy</c> on a nullable field. An oblivious type is
    /// TORP0020's, so it is not reported twice.
    /// </summary>
    private void RequireLiftedForNullable(DslCall convertedBy, FieldTarget target)
    {
        if (TorporNames.IsNullableColumnConversion(convertedBy.Method.ContainingType))
        {
            return;
        }

        var domain = NonNullableDomainOf(target.FieldType);

        if (domain is not null)
        {
            Report(
                MappingDiagnostics.NullableConverterField,
                convertedBy.Call,
                target.Description,
                TypeDisplay.Readable(domain)
            );
        }
    }

    /// <summary>
    /// Reports (TORP0025) a converter whose provider type is a <c>Nullable&lt;X&gt;</c>. The
    /// <c>notnull</c> constraint only warns (CS8714), and not at all in a nullable-disabled mapping,
    /// but the binder must never receive a <c>Nullable&lt;X&gt;</c> (ADR-0006, Decision 4).
    /// </summary>
    private void RequireNonNullableProvider(
        DslCall convertedBy,
        ITypeSymbol converter,
        ITypeSymbol provider
    )
    {
        if (
            provider is INamedTypeSymbol
            {
                OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
            } nullable
        )
        {
            Report(
                MappingDiagnostics.NullableProviderType,
                convertedBy.Call,
                TypeDisplay.Readable(converter),
                TypeDisplay.Readable(provider),
                TypeDisplay.Readable(nullable.TypeArguments[0])
            );
        }
    }

    /// <summary>
    /// The type without its nullability when it is nullable (<c>T?</c> value type, or a reference
    /// type annotated <c>?</c>); null otherwise, oblivious types included.
    /// </summary>
    private static ITypeSymbol? NonNullableDomainOf(ITypeSymbol type) =>
        ColumnConversionRules.NonNullableDomainOf(type);

    private ITypeSymbol? DeclaringTypeOf(InvocationExpressionSyntax call, ITypeSymbol declaring)
    {
        if (IsBaseClassOfEntity(declaring))
        {
            return declaring;
        }

        Report(
            MappingDiagnostics.NotABaseClass,
            call,
            declaring.ToDisplayString(),
            _entity.ToDisplayString()
        );

        return null;
    }

    /// <summary>
    /// The column names of a composite <c>Columns</c> or <c>Key</c> call (ADR-0026): every argument is a
    /// distinct non-empty compile-time string. None (reported, TORP0113) when one is not.
    /// </summary>
    private List<string>? ColumnNamesOf(DslCall dsl)
    {
        var names = new List<string>();

        foreach (var argument in dsl.Call.ArgumentList.Arguments)
        {
            var constant = _model.GetConstantValue(argument.Expression, _cancellation);

            if (
                constant is not { HasValue: true, Value: string name }
                || string.IsNullOrWhiteSpace(name)
            )
            {
                Report(MappingDiagnostics.InvalidColumnList, dsl.Call, dsl.Method.Name);

                return null;
            }

            names.Add(name);
        }

        if (names.Count == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Count)
        {
            Report(MappingDiagnostics.InvalidColumnList, dsl.Call, dsl.Method.Name);

            return null;
        }

        return names;
    }

    /// <summary>The name passed to <paramref name="parameter"/>; null (reported) when not a non-empty constant.</summary>
    private string? ConstantName(DslCall dsl, string parameter)
    {
        var argument = DslArgument.For(dsl.Call, dsl.Method, parameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is not { HasValue: true, Value: string name })
        {
            Report(MappingDiagnostics.NonConstantName, dsl.Call, dsl.Method.Name);

            return null;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            Report(MappingDiagnostics.EmptyName, dsl.Call, dsl.Method.Name);

            return null;
        }

        return name;
    }

    private IPropertySymbol? SelectedProperty(DslCall root, INamedTypeSymbol owner)
    {
        var argument = DslArgument.For(root.Call, root.Method, TorporNames.PropertyParameter);

        if (
            DslLambda.Of(argument)
                is {
                    ExpressionBody: MemberAccessExpressionSyntax
                    {
                        Expression: IdentifierNameSyntax receiver
                    } access
                } lambda
            && receiver.Identifier.ValueText == lambda.Parameter
            && _model.GetSymbolInfo(access, _cancellation).Symbol is IPropertySymbol property
        )
        {
            if (SymbolEqualityComparer.Default.Equals(property.ContainingType, owner))
            {
                return property;
            }

            if (
                SymbolEqualityComparer.Default.Equals(owner, _entity)
                && IsBaseClassOfEntity(property.ContainingType)
            )
            {
                Report(
                    MappingDiagnostics.InheritedProperty,
                    root.Call,
                    property.Name,
                    property.ContainingType.ToDisplayString(),
                    property.Type.ToDisplayString()
                );

                return null;
            }
        }

        Report(MappingDiagnostics.UnsupportedSelector, root.Call);

        return null;
    }

    private bool IsBaseClassOfEntity(ITypeSymbol candidate)
    {
        for (var type = _entity.BaseType; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, candidate))
            {
                return true;
            }
        }

        return false;
    }

    private bool IsEquatableStruct(INamedTypeSymbol type) =>
        type.IsValueType && IsEquatableToItself(type);

    private bool IsEquatableToItself(ITypeSymbol type) =>
        type.AllInterfaces.Any(@interface =>
            SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, _equatable)
            && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], type)
        );

    /// <summary>
    /// Reports (TORP0022) an identifier type the runtime contract cannot key on: it must be
    /// non-nullable and implement <c>IEquatable</c> of itself.
    /// </summary>
    private void RequireValidIdentifier(FieldTarget target, SyntaxNode node)
    {
        var type = target.FieldType;

        var isNullable =
            type.NullableAnnotation == NullableAnnotation.Annotated
            || type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

        if (isNullable || !IsEquatableToItself(type))
        {
            Report(MappingDiagnostics.InvalidIdentifierType, node, TypeDisplay.Readable(type));
        }
    }

    /// <summary>
    /// Reports (TORP0024) a scalar struct that does not implement <c>IEquatable</c> of itself:
    /// <c>EqualityComparer&lt;T&gt;.Default</c> would box it on every dirty check. Enums (the comparer
    /// is specialised for them) and primitives (which implement it) pass, and so does
    /// <c>Nullable&lt;T&gt;</c> of a struct that qualifies.
    /// </summary>
    private void RequireUnboxedComparison(ITypeSymbol fieldType, SyntaxNode node)
    {
        var type = UnderlyingOfNullable(fieldType) ?? fieldType;

        var boxes =
            type is { IsValueType: true, TypeKind: not TypeKind.Enum }
            && !IsEquatableToItself(type);

        if (boxes)
        {
            Report(MappingDiagnostics.BoxingComparison, node, TypeDisplay.Readable(type));
        }
    }

    private static ITypeSymbol? UnderlyingOfNullable(ITypeSymbol type) =>
        type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
            ? ((INamedTypeSymbol)type).TypeArguments[0]
            : null;

    /// <summary>Reports a type that the generated code, a sibling of the mapping, could not name.</summary>
    private void RequireVisible(ITypeSymbol type, SyntaxNode node)
    {
        if (!TypeAccessibility.IsVisibleToGeneratedCode(type))
        {
            Report(MappingDiagnostics.InaccessibleType, node, type.ToDisplayString());
        }
    }

    /// <summary>
    /// Reports (TORP0020, non-blocking) a reference type whose top-level nullability is unknown
    /// because it was declared with nullable annotations disabled.
    /// </summary>
    private void RequireKnownNullability(FieldTarget target, SyntaxNode node)
    {
        var type = target.FieldType;

        if (type.IsReferenceType && type.NullableAnnotation == NullableAnnotation.None)
        {
            Report(MappingDiagnostics.ObliviousNullability, node, target.Description);
        }
    }

    /// <summary>
    /// Counts the calls to <paramref name="method"/> the constructor attempts, valid or not, so a
    /// call that failed to read (and was reported) is not reported again as missing.
    /// </summary>
    private void RequireExactlyOnce(
        ClassDeclarationSyntax declaration,
        ConstructorDeclarationSyntax constructor,
        string method
    )
    {
        var count = constructor
            .DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Count(call =>
                IsEntityMappingCall(call, method)
                || (
                    method == TorporNames.Id && IsEntityMappingCall(call, TorporNames.ComponentAsId)
                )
            );

        if (count != 1)
        {
            Report(
                MappingDiagnostics.IncompleteMapping,
                declaration.Identifier,
                _entity.ToDisplayString(),
                method
            );
        }
    }

    private void ReportUnmappedFields(
        InvocationExpressionSyntax call,
        INamedTypeSymbol component,
        ComponentFields fields,
        IEnumerable<MappedColumn> columns
    )
    {
        var unmapped = fields.NotIn(columns.Select(column => column.FieldName));

        foreach (var field in unmapped)
        {
            Report(
                MappingDiagnostics.UnmappedComponentField,
                call,
                TypeDisplay.Readable(component),
                FieldDescription(field)
            );
        }
    }

    /// <summary>
    /// Whether <paramref name="call"/> calls the <c>ClassMapping</c> method <paramref name="method"/>,
    /// also when it fails overload resolution (see <see cref="BoundMethod"/>).
    /// </summary>
    private bool IsEntityMappingCall(InvocationExpressionSyntax call, string method)
    {
        return BoundMethod(call) is { } candidate
            && candidate.Name == method
            && TorporNames.IsClassMapping(candidate.ContainingType);
    }

    /// <summary>
    /// A PostgreSQL system column mapped as anything but a generated version (TORP0057): Torpor would
    /// insert or update it, and PostgreSQL refuses. A version already reported is not reported again.
    /// </summary>
    private void ReportSystemColumns(ClassDeclarationSyntax declaration)
    {
        if (_discriminator is { } discriminator && SystemColumns.Contains(discriminator.ColumnName))
        {
            Report(
                MappingDiagnostics.SystemColumnMapped,
                declaration.Identifier,
                discriminator.ColumnName,
                _entity.Name
            );
        }

        var written = _members.Where(member =>
            !member.IsGeneratedVersion && !_diagnosedVersions.Contains(member.FieldName)
        );

        foreach (var column in written.SelectMany(member => member.Columns))
        {
            if (SystemColumns.Contains(column.ColumnName))
            {
                Report(
                    MappingDiagnostics.SystemColumnMapped,
                    declaration.Identifier,
                    column.ColumnName,
                    _entity.Name
                );
            }
        }
    }

    /// <summary>
    /// Decides, once, which columns of a composite reference are shared (ADR-0026, Decision 3): those
    /// another member of the entity maps, by exact name, when that member lends its columns
    /// (<see cref="MemberMap.LendsItsColumns"/>). That member writes the column, so the reference keeps
    /// only the columns of its own and records the shared ones; a column of a reference or of the
    /// tenant stays the reference's, and is a duplicate (TORP0006). A reference that would keep none
    /// writes nothing (TORP0115).
    /// </summary>
    private void ShareReferenceColumns()
    {
        var mapped = new HashSet<string>(
            _members
                .Where(member => member.LendsItsColumns)
                .SelectMany(member => member.Columns)
                .Select(column => column.ColumnName),
            StringComparer.Ordinal
        );

        var unlent = new HashSet<string>(
            _members
                .Where(member => member.RefusesToLend)
                .SelectMany(member => member.Columns)
                .Select(column => column.ColumnName),
            StringComparer.Ordinal
        );

        for (var index = 0; index < _members.Count; index++)
        {
            var member = _members[index];

            if (member.Reference is not { IsComposite: true } reference)
            {
                continue;
            }

            var refused = member
                .Columns.Where(column => unlent.Contains(column.ColumnName))
                .ToList();

            foreach (var column in refused)
            {
                Add(
                    MappingDiagnostics.SharedColumnNotAKeyLeaf,
                    reference.Call,
                    [column.ColumnName, member.FieldName, OwnerOf(column.ColumnName)]
                );
            }

            var own = member
                .Columns.Where(column =>
                    !mapped.Contains(column.ColumnName) && !unlent.Contains(column.ColumnName)
                )
                .ToList();

            if (refused.Count > 0)
            {
                _members[index] = member with { Columns = EquatableArray.From(own) };

                continue;
            }

            if (own.Count == 0)
            {
                Add(MappingDiagnostics.EveryKeyColumnShared, reference.Call, [member.FieldName]);

                continue;
            }

            _members[index] = member with
            {
                Columns = EquatableArray.From(own),
                Reference = reference with
                {
                    SharedColumns = EquatableArray.From(
                        reference.KeyColumns.Where(mapped.Contains)
                    ),
                },
            };
        }
    }

    /// <summary>The member that maps a column, for messages.</summary>
    private string OwnerOf(string columnName) =>
        _members
            .Where(member => !member.IsReference)
            .First(member => member.Columns.Any(column => column.ColumnName == columnName))
            .Description;

    private void ReportDuplicateColumns(ClassDeclarationSyntax declaration)
    {
        if (_discriminator is { } discriminator)
        {
            foreach (
                var column in _members
                    .SelectMany(member => member.Columns)
                    .Where(column =>
                        string.Equals(
                            column.ColumnName,
                            discriminator.ColumnName,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
            )
            {
                Report(
                    MappingDiagnostics.DuplicateHierarchyColumn,
                    declaration.Identifier,
                    column.ColumnName,
                    _entity.Name,
                    $"discriminator '{discriminator.ColumnName}', {column.Description}"
                );
            }
        }

        var duplicates = _members
            .SelectMany(member => member.Columns)
            .GroupBy(column => column.ColumnName, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);

        foreach (var group in duplicates)
        {
            Report(MappingDiagnostics.DuplicateColumn, declaration.Identifier, group.Key);
        }

        // Distinct names that only differ in case: query results are matched ignoring case
        // (ADR-0006, Decision 8), so both would claim the same result column.
        var caseOnly = _members
            .SelectMany(member => member.Columns)
            .Select(column => column.ColumnName)
            .Distinct(StringComparer.Ordinal)
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (var group in caseOnly)
        {
            Report(
                MappingDiagnostics.ColumnsDifferOnlyInCase,
                declaration.Identifier,
                string.Join(", ", group.Select(name => $"'{name}'"))
            );
        }
    }

    /// <summary>
    /// Every accessor name must be unique ignoring letter case: a snapshot constructor parameter is
    /// the member name with a lower-case first letter, so <c>Foo</c> and <c>foo</c> would collide.
    /// </summary>
    private void ReportDuplicateMembers(ClassDeclarationSyntax declaration)
    {
        var collisions = _members
            .SelectMany(member => member.AccessorNames)
            .Concat(_collections.SelectMany(collection => collection.AccessorNames))
            .Concat(_manyToMany.Maps.Select(collection => collection.Name))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (var group in collisions)
        {
            var names = string.Join(", ", group.Select(name => $"'{name}'"));

            Report(MappingDiagnostics.DuplicateMember, declaration.Identifier, names);
        }
    }

    /// <summary>
    /// A component field accessor (<c>Total</c> + <c>Amount</c>) is checked as a whole: its parts may
    /// be anything, such as a field named <c>_toString</c>, as long as the joined name is usable.
    /// </summary>
    private void ReportUnusableComponentAccessors(ClassDeclarationSyntax declaration)
    {
        var unusable = _members
            .Where(member => member.IsComponent)
            .SelectMany(member => member.Columns.Select(column => (Member: member, Column: column)))
            .Where(pair => !_memberNames.Accepts(pair.Member.AccessorOf(pair.Column)));

        foreach (var (member, column) in unusable)
        {
            Report(
                MappingDiagnostics.InvalidMemberName,
                declaration.Identifier,
                member.AccessorOf(column),
                $"{member.FieldName}.{column.FieldName}"
            );
        }
    }

    private void ReportGeneratedTypeConflicts(
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol mapping,
        string typeStem
    )
    {
        var generatedTypes = GeneratedTypesOf(typeStem);

        var conflicts = generatedTypes.Where(type => IsTaken(mapping, type));

        foreach (var type in conflicts)
        {
            Report(
                MappingDiagnostics.GeneratedTypeConflict,
                declaration.Identifier,
                mapping.ContainingNamespace.ToDisplayString(),
                type,
                mapping.Name
            );
        }
    }

    private bool IsTaken(INamedTypeSymbol mapping, string type) =>
        mapping.ContainingNamespace.GetTypeMembers(type).Any(IsDeclaredOutsideTorporOutput);

    /// <summary>
    /// Whether a type that has a generated type's name conflicts with it. The generator runs before its
    /// output exists, so every such type does; the field-use read runs after, when the generator's
    /// own types exist too, so only one declared anywhere else does (<see cref="TorporOutput"/>).
    /// </summary>
    private bool IsDeclaredOutsideTorporOutput(INamedTypeSymbol type) =>
        !ReadsFieldUse
        || type.Locations.Any(location =>
            location.SourceTree is not { } tree || !TorporOutput.Contains(tree)
        );

    /// <summary>The types the mapping generates; the association descriptors only for an entity with a reference or a collection (ADR-0017, Decision 5; ADR-0022).</summary>
    private string[] GeneratedTypesOf(string typeStem)
    {
        // Whether a subclass gets associations, inherited ones included, only the hierarchy knows.
        string[] generated = _isSubclass
            ? [GeneratedCodeNames.CriteriaTypeOf(typeStem)]
            :
            [
                GeneratedCodeNames.SnapshotTypeOf(typeStem),
                GeneratedCodeNames.PersistenceTypeOf(typeStem),
                GeneratedCodeNames.CriteriaTypeOf(typeStem),
            ];

        return
            !_isSubclass
            && (
                _collections.Count > 0
                || _elementBags.Maps.Count > 0
                || _manyToMany.Maps.Count > 0
                || _members.Any(member => member.IsReference && !member.Reference!.IsKeyOnly)
            )
            ? [.. generated, GeneratedCodeNames.AssociationsTypeOf(typeStem)]
            : generated;
    }

    private void Report(
        DiagnosticDescriptor descriptor,
        SyntaxNode node,
        params string[] arguments
    ) => Add(descriptor, SourceSpan.Of(node), arguments);

    private void Report(
        DiagnosticDescriptor descriptor,
        SyntaxToken token,
        params string[] arguments
    ) => Add(descriptor, SourceSpan.Of(token), arguments);

    private void Add(DiagnosticDescriptor descriptor, SourceSpan? span, string[] arguments)
    {
        var diagnostic = PipelineDiagnostic.OfSpan(
            descriptor,
            span,
            EquatableArray.From(arguments)
        );

        _diagnostics.Add(diagnostic);

        if (diagnostic.IsBlocking)
        {
            _blockingCount++;
        }
    }

    private MappingResult Result(
        EntityMap? map,
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol mapping,
        SubclassMap? subclass = null
    ) =>
        new(
            map,
            EquatableArray.From(_diagnostics),
            ClrIdentity.KeyOf(_entity),
            Subclass: subclass,
            IsSubclass: _isSubclass,
            IsAbstract: _entity.IsAbstract,
            MappingName: mapping.Name,
            MappingMetadataName: ClrIdentity.MetadataNameOf(mapping),
            EntityDisplayName: TypeDisplay.Readable(_entity),
            DeclarationSpan: SourceSpan.Of(declaration.Identifier),
            AncestorIdentities: _ancestors
        );

    /// <summary>The generator's read of one mapping candidate; none when it is no <c>ClassMapping</c>.</summary>
    public static MappingResult? Read(
        GeneratorSyntaxContext context,
        CancellationToken cancellation
    )
    {
        var declaration = (ClassDeclarationSyntax)context.Node;

        if (MappingOf(context.SemanticModel, declaration, cancellation) is not { } found)
        {
            return null;
        }

        return Reader(
                context.SemanticModel,
                found,
                ReadPurpose.Generation,
                referenceType: null,
                cancellation
            )
            .ReadMapping(declaration, found.Mapping);
    }

    /// <summary>
    /// The mapping as the generator reads it, read after the generators have run
    /// (<see cref="ReadPurpose.FieldUse"/>), with the instance fields of the domain that its generated
    /// accessors read and write, as definitions. The fields count only when the mapping is accepted,
    /// by this read and by the resolution of its references (<see cref="MappedFields"/>). None when
    /// the class is no mapping.
    /// </summary>
    /// <param name="model">The semantic model of the mapping's tree.</param>
    /// <param name="declaration">A class the mapping pipeline's syntactic filter accepted.</param>
    /// <param name="referenceType">
    /// The definition of the reference type the assembly declares (ADR-0022), when the generator
    /// accepts it; a reference that is not key-only uses no field without it.
    /// </param>
    /// <param name="cancellation">Cancels the read.</param>
    public static MappingFieldUse? ReadFieldUse(
        SemanticModel model,
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol? referenceType,
        CancellationToken cancellation
    )
    {
        if (MappingOf(model, declaration, cancellation) is not { } found)
        {
            return null;
        }

        var reader = Reader(model, found, ReadPurpose.FieldUse, referenceType, cancellation);

        return new MappingFieldUse(
            reader.ReadMapping(declaration, found.Mapping),
            reader._usedFields
        );
    }

    /// <summary>The semantic gate of both reads: the class derives from <c>ClassMapping&lt;TEntity&gt;</c> or <c>SubclassMapping&lt;TSub&gt;</c> of a named entity.</summary>
    private static (INamedTypeSymbol Mapping, INamedTypeSymbol Entity, bool IsSubclass)? MappingOf(
        SemanticModel model,
        ClassDeclarationSyntax declaration,
        CancellationToken cancellation
    )
    {
        if (
            model.GetDeclaredSymbol(declaration, cancellation) is not INamedTypeSymbol mapping
            || mapping.BaseType is not { } baseType
        )
        {
            return null;
        }

        if (
            TorporNames.IsClassMapping(baseType)
            && baseType.TypeArguments[0] is INamedTypeSymbol entity
        )
        {
            return (mapping, entity, false);
        }

        if (
            TorporNames.IsSubclassMapping(baseType)
            && baseType.TypeArguments[0] is INamedTypeSymbol sub
            && sub.TypeKind != TypeKind.Error
        )
        {
            return (mapping, sub, true);
        }

        return null;
    }

    // An invalid mapping name is reported before any member is named, so the fallback stem never
    // reaches generated code.
    private static MappingReader Reader(
        SemanticModel model,
        (INamedTypeSymbol Mapping, INamedTypeSymbol Entity, bool IsSubclass) found,
        ReadPurpose purpose,
        INamedTypeSymbol? referenceType,
        CancellationToken cancellation
    ) =>
        new(
            model,
            found.Entity,
            EntityMap.TypeStemOf(found.Mapping.Name) ?? found.Mapping.Name,
            found.IsSubclass,
            purpose,
            referenceType,
            cancellation
        );

    /// <summary>
    /// Records, for the field-use read, the instance field <paramref name="name"/> of
    /// <paramref name="owner"/> when it has the type the generated accessor declares: the accessor
    /// binds to nothing else.
    /// </summary>
    private void UseField(ITypeSymbol owner, string name, ITypeSymbol? accessorType)
    {
        if (!ReadsFieldUse || accessorType is null)
        {
            return;
        }

        UseField(
            owner
                .GetMembers(name)
                .OfType<IFieldSymbol>()
                .FirstOrDefault(field =>
                    !field.IsStatic
                    && SymbolEqualityComparer.Default.Equals(field.Type, accessorType)
                )
        );
    }

    /// <summary>Records a field the reader resolved, for the field-use read.</summary>
    private void UseField(IFieldSymbol? field)
    {
        if (ReadsFieldUse && field is { IsStatic: false })
        {
            _usedFields.Add(field.OriginalDefinition);
        }
    }

    private static MappedColumn Column(
        FieldTarget target,
        string columnName,
        ColumnSettings settings
    )
    {
        var valueType = ColumnValueType.Of(target.FieldType);

        var (providerIsReference, supportsColumnSlice) = SliceCapabilitiesOf(
            target.FieldType,
            settings
        );

        return new MappedColumn(
            target.Source,
            target.Name,
            target.FieldName,
            valueType.FieldType,
            TypeDisplay.Readable(target.FieldType),
            valueType.ReadType,
            valueType.NullHandling,
            columnName,
            settings.Conversion,
            settings.ProviderGetter ?? valueType.ReadGetter,
            settings.ValueIsPublic ?? PublicType(ReadValueType(target.FieldType)),
            settings.ProviderIsText
                ?? ReadValueType(target.FieldType).SpecialType == SpecialType.System_String,
            EnumConstant.Of(ReadValueType(target.FieldType)),
            providerIsReference,
            supportsColumnSlice
        );
    }

    private static (bool ProviderIsReference, bool SupportsColumnSlice) SliceCapabilitiesOf(
        ITypeSymbol fieldType,
        ColumnSettings settings
    )
    {
        if (settings.Conversion is JsonbConversion)
        {
            return (true, true);
        }

        if (settings.Conversion is EnumConversion)
        {
            return (settings.Conversion.Provider == "string", true);
        }

        var provider = settings.ProviderSymbol ?? ReadValueType(fieldType);

        return (provider.IsReferenceType, SupportsColumnSlice(provider));
    }

    private static bool SupportsColumnSlice(ITypeSymbol type)
    {
        if (type.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
        {
            type = ((INamedTypeSymbol)type).TypeArguments[0];
        }

        if (type.SpecialType is SpecialType.System_Byte or SpecialType.System_SByte)
        {
            return false;
        }

        if (type is IArrayTypeSymbol array)
        {
            return array.IsSZArray && array.ElementType.SpecialType == SpecialType.System_Byte;
        }

        if (type.SpecialType == SpecialType.System_String)
        {
            return true;
        }

        if (type.SpecialType == SpecialType.System_Collections_IEnumerable)
        {
            return false;
        }

        return !type.AllInterfaces.Any(iface =>
            iface.SpecialType == SpecialType.System_Collections_IEnumerable
        );
    }

    private static bool PublicType(ITypeSymbol type) => ColumnConversionRules.IsPublicType(type);

    private static ITypeSymbol ReadValueType(ITypeSymbol type) =>
        ColumnConversionRules.ReadValueType(type);

    // Every query-nameable column, comparable or not: a query names a non-comparable column (the
    // generated version) to get its refusal, so its name must be unique too. A composite reference's
    // leaves are named only by the resolution, which checks the conflicts that involve them.
    private void ReportCriteriaNameConflicts(ClassDeclarationSyntax declaration, EntityMap map) =>
        ReportCriteriaConflicts(declaration, GeneratedNameConflicts.Criteria(map));

    private void ReportCriteriaNameConflicts(
        ClassDeclarationSyntax declaration,
        SubclassMap subclass
    ) =>
        ReportCriteriaConflicts(
            declaration,
            GeneratedNameConflicts.Criteria(
                subclass.TypeStem,
                hasComponentId: false,
                subclass.CriteriaType,
                subclass.CriteriaColumns
            )
        );

    private void ReportCriteriaConflicts(
        ClassDeclarationSyntax declaration,
        IEnumerable<CriteriaConflict> conflicts
    )
    {
        foreach (var conflict in conflicts)
        {
            if (
                GeneratedNameConflicts.IsComposite(conflict.Member)
                || conflict.Other is { } other && GeneratedNameConflicts.IsComposite(other)
            )
            {
                continue;
            }

            Report(
                MappingDiagnostics.CriteriaMemberConflict,
                declaration.Identifier,
                conflict.Name,
                conflict.Source,
                conflict.Against
            );
        }
    }

    /// <summary>
    /// An identifier is a key and never NULL, so one whose nullability is unknown (reported as
    /// TORP0020) is read as non-nullable instead of falling back to nullable like other columns.
    /// </summary>
    private static FieldTarget IdentifierTarget(FieldTarget target) =>
        target.FieldType is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.None }
            ? target with
            {
                FieldType = target.FieldType.WithNullableAnnotation(
                    NullableAnnotation.NotAnnotated
                ),
            }
            : target;

    /// <summary>
    /// The domain type the converter declares for this field and provider: the field type up to
    /// nullability, or null when the converter does not implement a matching interface.
    /// </summary>
    private static ITypeSymbol? DeclaredDomain(
        ITypeSymbol converter,
        ITypeSymbol provider,
        ITypeSymbol fieldType
    ) => ColumnConversionRules.DeclaredDomain(converter, provider, fieldType);

    /// <summary><c>&lt;Currency&gt;k__BackingField</c> → <c>auto-property 'Currency'</c>; <c>_x</c> → <c>field '_x'</c>.</summary>
    private static string FieldDescription(string fieldName) =>
        BackingFields.PropertyOf(fieldName) is { } property
            ? $"auto-property '{property}'"
            : $"field '{fieldName}'";

    /// <summary>The field a column is read into, as named by one DSL call.</summary>
    private sealed record FieldTarget(
        ColumnSource Source,
        string Name,
        string FieldName,
        ITypeSymbol FieldType
    )
    {
        /// <summary>What the member name derives from: the property, or the field.</summary>
        public string NamedAfter =>
            Source == ColumnSource.Property
                ? BackingFields.PropertyOf(FieldName) ?? FieldName
                : FieldName;

        /// <summary>How the field is named in component mismatch messages.</summary>
        public string Description =>
            Source == ColumnSource.Property
                ? $"'{FieldName}' (auto-property '{Name}')"
                : $"'{FieldName}'";
    }

    private readonly record struct DslCall(InvocationExpressionSyntax Call, IMethodSymbol Method);

    /// <summary>A component column and the struct field it is read into.</summary>
    private readonly record struct ComponentColumn(MappedColumn Column, IFieldSymbol Field);

    private readonly record struct DslChain(DslCall Root, IReadOnlyList<DslCall> Modifiers);

    private sealed record ColumnSettings(
        string? Column,
        ColumnConversion? Conversion,
        TypedGetter? ProviderGetter,
        ITypeSymbol? DeclaringType,
        bool? ValueIsPublic,
        bool? ProviderIsText,
        string? StorageMethod = null,
        IReadOnlyList<string>? ColumnNames = null,
        ITypeSymbol? ProviderSymbol = null
    )
    {
        public static ColumnSettings Defaults { get; } = new(null, null, null, null, null, null);
    }
}
