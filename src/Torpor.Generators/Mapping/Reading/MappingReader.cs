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
    private readonly CancellationToken _cancellation;
    private readonly List<PipelineDiagnostic> _diagnostics = [];
    private readonly List<MemberMap> _members = [];
    private readonly List<string> _tables = [];
    private readonly List<InvocationExpressionSyntax> _idCalls = [];

    private MappingReader(
        SemanticModel model,
        INamedTypeSymbol entity,
        CancellationToken cancellation
    )
    {
        _model = model;
        _entity = entity;
        _equatable = model.Compilation.GetTypeByMetadataName(EquatableMetadataName);
        _cancellation = cancellation;
    }

    private MappingResult ReadMapping(ClassDeclarationSyntax declaration, INamedTypeSymbol mapping)
    {
        if (
            mapping.IsGenericType
            || mapping.ContainingType is not null
            || mapping.DeclaringSyntaxReferences.Length > 1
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

        RequireExactlyOnce(declaration, _tables.Count, TorporNames.Table);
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

        var (call, method) = chain.Root;

        switch (method.Name)
        {
            case TorporNames.Table:
                AddTable(call);

                break;

            case TorporNames.Id:
                _idCalls.Add(call);
                AddField(MemberKind.Id, call, method, chain.Modifiers);

                break;

            case TorporNames.Field:
                AddField(MemberKind.Field, call, method, chain.Modifiers);

                break;

            case TorporNames.Property:
                AddProperty(call, chain.Modifiers);

                break;

            case TorporNames.Component:
                AddComponent(call, method);

                break;

            default:
                Report(MappingDiagnostics.UnsupportedStatement, call, call.ToString());

                break;
        }
    }

    private void AddTable(InvocationExpressionSyntax call)
    {
        if (ConstantName(call, TorporNames.Table) is { } table)
        {
            _tables.Add(table);
        }
    }

    private void AddField(
        MemberKind kind,
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        IReadOnlyList<DslCall> modifiers
    )
    {
        if (ConstantName(call, method.Name) is not { } fieldName)
        {
            return;
        }

        var target = new FieldTarget(
            ColumnSource.Field,
            ColumnNaming.MemberName(fieldName),
            fieldName,
            method.TypeArguments[0]
        );

        AddMember(kind, target, modifiers);
    }

    private void AddProperty(InvocationExpressionSyntax call, IReadOnlyList<DslCall> modifiers)
    {
        if (SelectedProperty(call, _entity) is not { } property)
        {
            return;
        }

        var target = new FieldTarget(
            ColumnSource.Property,
            property.Name,
            ColumnNaming.BackingField(property.Name),
            property.Type
        );

        AddMember(MemberKind.Property, target, modifiers);
    }

    private void AddMember(MemberKind kind, FieldTarget target, IReadOnlyList<DslCall> modifiers)
    {
        var settings = ReadModifiers(modifiers, allowDeclaredOn: true);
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

    private void AddComponent(InvocationExpressionSyntax call, IMethodSymbol method)
    {
        if (ConstantName(call, TorporNames.Component) is not { } fieldName)
        {
            return;
        }

        var arguments = call.ArgumentList.Arguments;
        var componentType = method.TypeArguments[0];

        if (
            arguments.Count < 2
            || arguments[1].Expression is not SimpleLambdaExpressionSyntax lambda
        )
        {
            Report(
                MappingDiagnostics.UnsupportedStatement,
                call,
                "component columns must be declared in a lambda"
            );

            return;
        }

        if (componentType is not INamedTypeSymbol component || !IsEquatableStruct(component))
        {
            Report(MappingDiagnostics.InvalidComponent, call, componentType.ToDisplayString());

            return;
        }

        var name = ColumnNaming.MemberName(fieldName);

        var columns = ExpressionsOf(lambda.ExpressionBody, lambda.Block)
            .Select(expression => ReadComponentColumn(expression, component, name))
            .OfType<ColumnMap>()
            .ToList();

        if (columns.Count == 0)
        {
            Report(MappingDiagnostics.InvalidComponent, call, component.ToDisplayString());

            return;
        }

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
        string ownerName
    )
    {
        if (!TryReadChain(expression, TorporNames.IsComponentMapping, out var chain))
        {
            return null;
        }

        var (call, method) = chain.Root;

        if (ComponentTarget(call, method, component) is not { } target)
        {
            return null;
        }

        var settings = ReadModifiers(chain.Modifiers, allowDeclaredOn: false);
        var columnName = settings.Column ?? ColumnNaming.ColumnName(ownerName + target.Name);

        return Column(target, columnName, settings);
    }

    private FieldTarget? ComponentTarget(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        INamedTypeSymbol component
    )
    {
        if (method.Name == TorporNames.Field && ConstantName(call, TorporNames.Field) is { } field)
        {
            return new FieldTarget(
                ColumnSource.Field,
                ColumnNaming.MemberName(field),
                field,
                method.TypeArguments[0]
            );
        }

        if (
            method.Name == TorporNames.Property
            && SelectedProperty(call, component) is { } property
        )
        {
            return new FieldTarget(
                ColumnSource.Property,
                property.Name,
                ColumnNaming.BackingField(property.Name),
                property.Type
            );
        }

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

    private ColumnSettings ReadModifiers(IReadOnlyList<DslCall> modifiers, bool allowDeclaredOn)
    {
        ReportRepeatedSettings(modifiers);

        return modifiers.Aggregate(ColumnSettings.Defaults, (settings, modifier) =>
            ApplyModifier(settings, modifier, allowDeclaredOn)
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
        bool allowDeclaredOn
    )
    {
        var (call, method) = modifier;

        switch (method.Name)
        {
            case TorporNames.Column:
                return settings with { Column = ConstantName(call, TorporNames.Column) };

            case TorporNames.ConvertedBy:
                return settings with { Conversion = ConversionOf(method) };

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

    private string? DeclaringTypeOf(InvocationExpressionSyntax call, ITypeSymbol declaring)
    {
        for (var type = _entity.BaseType; type is not null; type = type.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(type, declaring))
            {
                return TypeDisplay.Qualified(declaring);
            }
        }

        Report(
            MappingDiagnostics.NotABaseClass,
            call,
            declaring.ToDisplayString(),
            _entity.ToDisplayString()
        );

        return null;
    }

    private string? ConstantName(InvocationExpressionSyntax call, string argumentOf)
    {
        var arguments = call.ArgumentList.Arguments;

        if (
            arguments.Count > 0
            && _model.GetConstantValue(arguments[0].Expression, _cancellation)
                is { HasValue: true, Value: string { Length: > 0 } name }
        )
        {
            return name;
        }

        Report(MappingDiagnostics.NonConstantName, call, argumentOf);

        return null;
    }

    private IPropertySymbol? SelectedProperty(InvocationExpressionSyntax call, ITypeSymbol owner)
    {
        var arguments = call.ArgumentList.Arguments;

        if (
            arguments.Count == 1
            && arguments[0].Expression is SimpleLambdaExpressionSyntax lambda
            && lambda.ExpressionBody
                is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax receiver } access
            && receiver.Identifier.Text == lambda.Parameter.Identifier.Text
            && _model.GetSymbolInfo(access, _cancellation).Symbol is IPropertySymbol property
            && SymbolEqualityComparer.Default.Equals(property.ContainingType, owner)
        )
        {
            return property;
        }

        Report(MappingDiagnostics.UnsupportedSelector, call);

        return null;
    }

    private bool IsEquatableStruct(INamedTypeSymbol type) =>
        type.IsValueType
        && type.AllInterfaces.Any(@interface =>
            SymbolEqualityComparer.Default.Equals(@interface.OriginalDefinition, _equatable)
            && SymbolEqualityComparer.Default.Equals(@interface.TypeArguments[0], type)
        );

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

    private void ReportDuplicates(ClassDeclarationSyntax declaration)
    {
        var columns = _members
            .SelectMany(member => member.Columns)
            .Select(column => column.ColumnName);

        foreach (var column in Duplicates(columns))
        {
            Report(MappingDiagnostics.DuplicateColumn, declaration.Identifier, column);
        }

        var accessors = _members
            .SelectMany(member => member.AccessorNames)
            .Append(EntityMap.ReservedAccessor);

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
    ) => Report(descriptor, token.Parent!, arguments);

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

        var reader = new MappingReader(context.SemanticModel, entity, cancellation);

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
            valueType.IsNullable,
            columnName,
            settings.Conversion
        );
    }

    private static IEnumerable<string> Duplicates(IEnumerable<string> names) =>
        names.GroupBy(name => name).Where(group => group.Count() > 1).Select(group => group.Key);

    private static ColumnConversion ConversionOf(IMethodSymbol convertedBy) =>
        new(
            TypeDisplay.Qualified(convertedBy.TypeArguments[0]),
            TypeDisplay.Qualified(convertedBy.TypeArguments[1])
        );

    /// <summary>The field a column is read into, as named by one DSL call.</summary>
    private sealed record FieldTarget(
        ColumnSource Source,
        string Name,
        string FieldName,
        ITypeSymbol FieldType
    );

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
