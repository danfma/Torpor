using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Reads the constructor body of one <c>ClassMapping&lt;TEntity&gt;</c> into an <see cref="EntityMap"/>,
/// without executing it. Anything that cannot be read statically becomes a diagnostic.
/// </summary>
internal sealed class MappingReader
{
    private const string EquatableMetadataName = "System.IEquatable`1";

    private readonly SemanticModel _model;
    private readonly INamedTypeSymbol _entity;
    private readonly INamedTypeSymbol? _equatable;
    private readonly GeneratedMemberNames _memberNames;
    private readonly CancellationToken _cancellation;
    private readonly List<PipelineDiagnostic> _diagnostics = [];
    private readonly List<MemberMap> _members = [];
    private readonly List<string> _tables = [];
    private readonly List<InvocationExpressionSyntax> _tableCalls = [];
    private readonly List<InvocationExpressionSyntax> _idCalls = [];

    private MappingReader(
        SemanticModel model,
        INamedTypeSymbol entity,
        string typeStem,
        CancellationToken cancellation
    )
    {
        _model = model;
        _entity = entity;
        _equatable = model.Compilation.GetTypeByMetadataName(EquatableMetadataName);
        _memberNames = new GeneratedMemberNames(typeStem);
        _cancellation = cancellation;
    }

    private MappingResult ReadMapping(ClassDeclarationSyntax declaration, INamedTypeSymbol mapping)
    {
        if (
            mapping.IsGenericType
            || mapping.ContainingType is not null
            || declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
        )
        {
            Report(MappingDiagnostics.UnsupportedMappingClass, declaration.Identifier);

            return Result(null);
        }

        if (EntityMap.TypeStemOf(mapping.Name) is not { } typeStem)
        {
            Report(MappingDiagnostics.InvalidMappingName, declaration.Identifier, mapping.Name);

            return Result(null);
        }

        var constructors = declaration
            .Members.OfType<ConstructorDeclarationSyntax>()
            .Where(constructor => !constructor.Modifiers.Any(SyntaxKind.StaticKeyword))
            .ToList();

        if (constructors.Count != 1 || constructors[0].ParameterList.Parameters.Count != 0)
        {
            Report(MappingDiagnostics.UnsupportedConstructor, declaration.Identifier);

            return Result(null);
        }

        var constructor = constructors[0];
        var body = ExpressionsOf(constructor.ExpressionBody?.Expression, constructor.Body);

        foreach (var expression in body)
        {
            ReadEntityDeclaration(expression);
        }

        // Calls are counted, not valid results, so an invalid Table(...) is reported only once.
        RequireExactlyOnce(declaration, _tableCalls.Count, TorporNames.Table);
        RequireExactlyOnce(declaration, _idCalls.Count, TorporNames.Id);
        ReportDuplicates(declaration);

        if (_diagnostics.Count > 0)
        {
            return Result(null);
        }

        var map = new EntityMap(
            mapping.ContainingNamespace.IsGlobalNamespace
                ? null
                : mapping.ContainingNamespace.ToDisplayString(),
            mapping.Name,
            typeStem,
            TypeDisplay.Qualified(_entity),
            TypeDisplay.Readable(_entity),
            _entity.Name,
            _tables[0],
            EquatableArray.From(_members)
        );

        ReportGeneratedTypeConflicts(declaration, mapping, map);

        return Result(_diagnostics.Count > 0 ? null : map);
    }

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
        if (!TryReadChain(expression, TorporNames.IsClassMapping, out var chain))
        {
            return;
        }

        var root = chain.Root;

        switch (root.Method.Name)
        {
            case TorporNames.Table:
                _tableCalls.Add(root.Call);
                AddTable(root);

                break;

            case TorporNames.Id:
                _idCalls.Add(root.Call);
                AddField(MemberKind.Id, root, chain.Modifiers);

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

            default:
                Report(MappingDiagnostics.UnsupportedStatement, root.Call, root.Call.ToString());

                break;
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

    private void AddMember(
        MemberKind kind,
        DslCall root,
        FieldTarget target,
        IReadOnlyList<DslCall> modifiers
    )
    {
        RequireVisible(target.FieldType, root.Call);

        var settings = ReadModifiers(modifiers, target.FieldType, allowDeclaredOn: true);
        var columnName = settings.Column ?? ColumnNaming.ColumnName(target.Name);
        var column = Column(target, columnName, settings);

        _members.Add(
            new MemberMap(
                kind,
                target.Name,
                settings.DeclaringType ?? TypeDisplay.Qualified(_entity),
                target.FieldName,
                column.FieldType,
                column.FieldTypeDisplay,
                EquatableArray.From([column])
            )
        );
    }

    private void AddComponent(DslCall root)
    {
        var (call, method) = root;

        if (ConstantName(root, TorporNames.FieldParameter) is not { } fieldName)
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

        if (componentType is not INamedTypeSymbol component || !IsEquatableStruct(component))
        {
            Report(MappingDiagnostics.InvalidComponent, call, componentType.ToDisplayString());

            return;
        }

        if (MemberNameOf(call, fieldName) is not { } name)
        {
            return;
        }

        RequireVisible(component, call);

        var fields = new ComponentFields(component);
        var errorsBefore = _diagnostics.Count;

        var columns = ExpressionsOf(lambda.ExpressionBody, lambda.Block)
            .Select(expression => ReadComponentColumn(expression, component, fields, name))
            .OfType<ColumnMap>()
            .ToList();

        // A failed column call was already reported; "maps no column" or "leaves fields unmapped"
        // would only repeat it.
        if (_diagnostics.Count > errorsBefore)
        {
            return;
        }

        if (columns.Count == 0)
        {
            Report(MappingDiagnostics.InvalidComponent, call, component.ToDisplayString());

            return;
        }

        ReportUnmappedFields(call, component, fields, columns);

        _members.Add(
            new MemberMap(
                MemberKind.Component,
                name,
                TypeDisplay.Qualified(_entity),
                fieldName,
                TypeDisplay.Qualified(component),
                TypeDisplay.Readable(component),
                EquatableArray.From(columns)
            )
        );
    }

    private ColumnMap? ReadComponentColumn(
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

        if (ComponentTargetOf(root, component, fields) is not { } target)
        {
            return null;
        }

        RequireVisible(target.FieldType, root.Call);

        var settings = ReadModifiers(chain.Modifiers, target.FieldType, allowDeclaredOn: false);
        var columnName = settings.Column ?? ColumnNaming.ColumnName(ownerName + target.Name);

        return Column(target, columnName, settings);
    }

    /// <summary>The field a component column is read into, checked against the struct's fields.</summary>
    private FieldTarget? ComponentTargetOf(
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

        if (target is null || fields.Declares(target.FieldName, target.FieldType))
        {
            return target;
        }

        Report(
            MappingDiagnostics.ComponentFieldMismatch,
            root.Call,
            TypeDisplay.Readable(component),
            target.Description,
            TypeDisplay.Readable(target.FieldType)
        );

        return null;
    }

    /// <summary>The field named by <c>Id&lt;T&gt;(field)</c> or <c>Field&lt;T&gt;(field)</c>.</summary>
    private FieldTarget? FieldTargetOf(DslCall root)
    {
        if (
            ConstantName(root, TorporNames.FieldParameter) is not { } fieldName
            || MemberNameOf(root.Call, fieldName) is not { } name
        )
        {
            return null;
        }

        return new FieldTarget(ColumnSource.Field, name, fieldName, root.Method.TypeArguments[0]);
    }

    /// <summary>The backing field of the auto-property selected by <c>Property(x =&gt; x.P)</c>.</summary>
    private FieldTarget? PropertyTargetOf(DslCall root, INamedTypeSymbol owner)
    {
        if (
            SelectedProperty(root, owner) is not { } property
            || MemberNameOf(root.Call, property.Name) is not { } name
        )
        {
            return null;
        }

        return new FieldTarget(
            ColumnSource.Property,
            name,
            ColumnNaming.BackingField(property.Name),
            property.Type
        );
    }

    /// <summary>The generated member name for a field or property; null (reported) when unusable.</summary>
    private string? MemberNameOf(InvocationExpressionSyntax call, string fieldName)
    {
        var name = ColumnNaming.MemberName(fieldName);

        if (_memberNames.Accepts(name))
        {
            return name;
        }

        Report(MappingDiagnostics.InvalidMemberName, call, name, fieldName);

        return null;
    }

    private bool TryReadChain(
        ExpressionSyntax expression,
        Func<INamedTypeSymbol, bool> isRoot,
        out DslChain chain
    )
    {
        var modifiers = new List<DslCall>();
        var current = expression;

        while (
            current is InvocationExpressionSyntax call
            && _model.GetSymbolInfo(call, _cancellation).Symbol is IMethodSymbol method
        )
        {
            if (TorporNames.IsColumnMapping(method.ContainingType))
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

        Report(MappingDiagnostics.UnsupportedStatement, expression, expression.ToString());
        chain = default;

        return false;
    }

    private ColumnSettings ReadModifiers(
        IReadOnlyList<DslCall> modifiers,
        ITypeSymbol fieldType,
        bool allowDeclaredOn
    )
    {
        ReportRepeatedSettings(modifiers);

        return modifiers.Aggregate(ColumnSettings.Defaults, (settings, modifier) =>
            ApplyModifier(settings, modifier, fieldType, allowDeclaredOn)
        );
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
        ITypeSymbol fieldType,
        bool allowDeclaredOn
    )
    {
        var (call, method) = modifier;

        switch (method.Name)
        {
            case TorporNames.Column:
                return settings with { Column = ConstantName(modifier, TorporNames.NameParameter) };

            case TorporNames.ConvertedBy:
                return settings with { Conversion = ConversionOf(modifier, fieldType) };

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

    private ColumnConversion ConversionOf(DslCall convertedBy, ITypeSymbol fieldType)
    {
        var converter = convertedBy.Method.TypeArguments[0];
        var provider = convertedBy.Method.TypeArguments[1];

        RequireVisible(converter, convertedBy.Call);
        RequireVisible(provider, convertedBy.Call);

        var domain = DeclaredDomain(converter, provider, fieldType) ?? fieldType;

        return new ColumnConversion(
            TypeDisplay.Qualified(converter),
            TypeDisplay.Qualified(domain),
            TypeDisplay.Qualified(provider)
        );
    }

    private string? DeclaringTypeOf(InvocationExpressionSyntax call, ITypeSymbol declaring)
    {
        if (IsBaseClassOfEntity(declaring))
        {
            return TypeDisplay.Qualified(declaring);
        }

        Report(
            MappingDiagnostics.NotABaseClass,
            call,
            declaring.ToDisplayString(),
            _entity.ToDisplayString()
        );

        return null;
    }

    /// <summary>The name or column passed to <paramref name="parameter"/>; null (reported) when not a constant.</summary>
    private string? ConstantName(DslCall dsl, string parameter)
    {
        var argument = DslArgument.For(dsl.Call, dsl.Method, parameter);

        if (
            argument is not null
            && _model.GetConstantValue(argument, _cancellation)
                is { HasValue: true, Value: string { Length: > 0 } name }
        )
        {
            return name;
        }

        Report(MappingDiagnostics.NonConstantName, dsl.Call, dsl.Method.Name);

        return null;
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
        type.IsValueType
        && type.AllInterfaces.Any(@interface =>
            SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, _equatable)
            && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], type)
        );

    /// <summary>Reports a type that the generated code, a sibling of the mapping, could not name.</summary>
    private void RequireVisible(ITypeSymbol type, SyntaxNode node)
    {
        if (!TypeAccessibility.IsVisibleToGeneratedCode(type))
        {
            Report(MappingDiagnostics.InaccessibleType, node, type.ToDisplayString());
        }
    }

    private void RequireExactlyOnce(ClassDeclarationSyntax declaration, int count, string method)
    {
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
        IEnumerable<ColumnMap> columns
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

    private void ReportDuplicates(ClassDeclarationSyntax declaration)
    {
        var columns = _members
            .SelectMany(member => member.Columns)
            .Select(column => column.ColumnName);

        foreach (var column in Duplicates(columns))
        {
            Report(MappingDiagnostics.DuplicateColumn, declaration.Identifier, column);
        }

        var accessors = _members.SelectMany(member => member.AccessorNames);

        foreach (var member in Duplicates(accessors))
        {
            Report(MappingDiagnostics.DuplicateMember, declaration.Identifier, member);
        }
    }

    private void ReportGeneratedTypeConflicts(
        ClassDeclarationSyntax declaration,
        INamedTypeSymbol mapping,
        EntityMap map
    )
    {
        var conflicts = new[] { map.SnapshotType, map.PersistenceType }.Where(type =>
            !mapping.ContainingNamespace.GetTypeMembers(type).IsEmpty
        );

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

    private void Report(
        DiagnosticDescriptor descriptor,
        SyntaxNode node,
        params string[] arguments
    ) =>
        _diagnostics.Add(
            new PipelineDiagnostic(descriptor, SourceSpan.Of(node), EquatableArray.From(arguments))
        );

    private void Report(
        DiagnosticDescriptor descriptor,
        SyntaxToken token,
        params string[] arguments
    ) =>
        _diagnostics.Add(
            new PipelineDiagnostic(descriptor, SourceSpan.Of(token), EquatableArray.From(arguments))
        );

    private MappingResult Result(EntityMap? map) => new(map, EquatableArray.From(_diagnostics));

    public static MappingResult? Read(
        GeneratorSyntaxContext context,
        CancellationToken cancellation
    )
    {
        var declaration = (ClassDeclarationSyntax)context.Node;

        if (
            context.SemanticModel.GetDeclaredSymbol(declaration, cancellation)
                is not INamedTypeSymbol mapping
            || mapping.BaseType is not { } baseType
            || !TorporNames.IsClassMapping(baseType)
            || baseType.TypeArguments[0] is not INamedTypeSymbol entity
        )
        {
            return null;
        }

        // An invalid mapping name is reported before any member is named, so the fallback stem
        // never reaches generated code.
        var typeStem = EntityMap.TypeStemOf(mapping.Name) ?? mapping.Name;
        var reader = new MappingReader(context.SemanticModel, entity, typeStem, cancellation);

        return reader.ReadMapping(declaration, mapping);
    }

    private static ColumnMap Column(FieldTarget target, string columnName, ColumnSettings settings)
    {
        var valueType = ColumnValueType.Of(target.FieldType);

        return new ColumnMap(
            target.Source,
            target.Name,
            target.FieldName,
            valueType.FieldType,
            TypeDisplay.Readable(target.FieldType),
            valueType.ReadType,
            valueType.NullHandling,
            columnName,
            settings.Conversion
        );
    }

    /// <summary>
    /// The domain type the converter declares for this field and provider: the field type up to
    /// nullability, or null when the converter does not implement a matching interface.
    /// </summary>
    private static ITypeSymbol? DeclaredDomain(
        ITypeSymbol converter,
        ITypeSymbol provider,
        ITypeSymbol fieldType
    ) =>
        converter
            .AllInterfaces.FirstOrDefault(@interface =>
                TorporNames.IsValueConverter(@interface)
                && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], fieldType)
                && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[1], provider)
            )
            ?.TypeArguments[0];

    /// <summary><c>&lt;Currency&gt;k__BackingField</c> → <c>auto-property 'Currency'</c>; <c>_x</c> → <c>field '_x'</c>.</summary>
    private static string FieldDescription(string fieldName) =>
        ColumnNaming.PropertyOf(fieldName) is { } property
            ? $"auto-property '{property}'"
            : $"field '{fieldName}'";

    private static IEnumerable<string> Duplicates(IEnumerable<string> names) =>
        names.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key);

    /// <summary>The field a column is read into, as named by one DSL call.</summary>
    private sealed record FieldTarget(
        ColumnSource Source,
        string Name,
        string FieldName,
        ITypeSymbol FieldType
    )
    {
        /// <summary>How the field is named in component mismatch messages.</summary>
        public string Description =>
            Source == ColumnSource.Property
                ? $"'{FieldName}' (auto-property '{Name}')"
                : $"'{FieldName}'";
    }

    private readonly record struct DslCall(InvocationExpressionSyntax Call, IMethodSymbol Method);

    private readonly record struct DslChain(DslCall Root, IReadOnlyList<DslCall> Modifiers);

    private sealed record ColumnSettings(
        string? Column,
        ColumnConversion? Conversion,
        string? DeclaringType
    )
    {
        public static ColumnSettings Defaults { get; } = new(null, null, null);
    }
}
