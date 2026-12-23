using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Pipeline;
using Torpor.Layout;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// Reads <c>ManyToMany&lt;TTarget&gt;</c> collections (ADR-0035) and checks what one mapping can tell
/// by itself. What needs the other mappings is checked by the <see cref="ManyToManyResolver"/>.
/// </summary>
internal sealed class ManyToManyReader(
    SemanticModel model,
    GeneratedMemberNames memberNames,
    Func<InvocationExpressionSyntax, IMethodSymbol, string?> fieldNameOf,
    Action<ITypeSymbol, SyntaxNode> requireVisible,
    Func<ITypeSymbol, bool> isPublic,
    Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
    Action<string, ITypeSymbol> useField,
    CancellationToken cancellation
)
{
    private readonly List<ManyToManyMap> _maps = [];

    public EquatableArray<ManyToManyMap> Maps => EquatableArray.From(_maps);

    public void Add(Call root, IReadOnlyList<Call> modifiers)
    {
        var target = root.Method.TypeArguments[0];

        if (target is ITypeParameterSymbol or IErrorTypeSymbol)
        {
            return;
        }

        if (fieldNameOf(root.Syntax, root.Method) is not { } fieldName)
        {
            return;
        }

        var name = GeneratedMemberNames.Of(fieldName);

        if (!memberNames.AcceptsCollection(name))
        {
            report(MappingDiagnostics.InvalidMemberName, root.Syntax, [name, fieldName]);

            return;
        }

        target = target.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
        requireVisible(target, root.Syntax);

        var declared = ReadModifiers(fieldName, modifiers);

        CheckSides(root, fieldName, declared);

        _maps.Add(MapOf(root, fieldName, name, target, declared));

        useField(fieldName, target);
    }

    private ManyToManyMap MapOf(
        Call root,
        string fieldName,
        string name,
        ITypeSymbol target,
        Declared declared
    ) =>
        new(
            _maps.Count,
            name,
            fieldName,
            TypeDisplay.Qualified(target),
            ClrIdentity.KeyOf(target),
            TypeDisplay.Readable(target),
            isPublic(target),
            declared.Table is { } table ? new MappedTable(declared.Schema, table) : null,
            declared.OwnerKey,
            declared.TargetKey,
            declared.TenantColumn,
            declared.InverseField,
            declared.Cascade,
            declared.BatchSize,
            declared.OptimisticLock && !declared.Has(TorporNames.Inverse),
            SourceSpan.Of(root.Syntax)
        );

    private Declared ReadModifiers(string collection, IReadOnlyList<Call> modifiers)
    {
        var declared = new Declared();

        foreach (var modifier in modifiers)
        {
            declared.Calls[modifier.Method.Name] = modifier.Syntax;
            Read(declared, collection, modifier);
        }

        return declared;
    }

    private void Read(Declared declared, string collection, Call modifier)
    {
        switch (modifier.Method.Name)
        {
            case TorporNames.Schema:
            case TorporNames.Table:
            case TorporNames.TenantColumn:
                ReadName(declared, collection, modifier);

                break;

            case TorporNames.Key:
                declared.OwnerKey = ColumnsOf(modifier);

                break;

            case TorporNames.ManyToMany:
                declared.TargetKey = ColumnsOf(modifier);

                break;

            case TorporNames.Inverse:
                declared.InverseField = fieldNameOf(modifier.Syntax, modifier.Method);

                break;

            case TorporNames.Cascade:
                declared.Cascade = CascadeOf(modifier, collection);

                break;

            case TorporNames.BatchSize:
                declared.BatchSize = BatchSizeOf(modifier, collection);

                break;

            case TorporNames.OptimisticLock:
                declared.OptimisticLock = OptimisticLockOf(modifier, collection);

                break;

            default:
                report(
                    MappingDiagnostics.UnsupportedStatement,
                    modifier.Syntax,
                    [modifier.Syntax.ToString()]
                );

                break;
        }
    }

    private void ReadName(Declared declared, string collection, Call modifier)
    {
        switch (modifier.Method.Name)
        {
            case TorporNames.Schema:
                declared.Schema = SchemaOrTenantColumnOf(
                    modifier,
                    TorporNames.NameParameter,
                    collection
                );

                break;

            case TorporNames.Table:
                declared.Table = NameOf(
                    modifier,
                    TorporNames.NameParameter,
                    MappingDiagnostics.InvalidManyToManyTable,
                    collection,
                    "must pass a non-empty compile-time constant to .Table(...)"
                );

                break;

            default:
                declared.TenantColumn = SchemaOrTenantColumnOf(
                    modifier,
                    TorporNames.ColumnParameter,
                    collection
                );

                break;
        }
    }

    /// <summary>The owning side names the table and both keys; the inverse side takes them from it.</summary>
    private void CheckSides(Call root, string collection, Declared declared)
    {
        if (declared.Has(TorporNames.Inverse))
        {
            CheckInverseSide(collection, declared);
        }
        else
        {
            CheckOwningSide(root, collection, declared);
        }
    }

    private void CheckOwningSide(Call root, string collection, Declared declared)
    {
        if (!declared.Has(TorporNames.Table))
        {
            report(
                MappingDiagnostics.InvalidManyToManyTable,
                root.Syntax,
                [collection, "must name its join table with .Table(\"name\")"]
            );
        }

        if (!declared.Has(TorporNames.Key) || !declared.Has(TorporNames.ManyToMany))
        {
            report(
                MappingDiagnostics.InvalidManyToManyKeys,
                root.Syntax,
                [collection, "must name both .Key(...) and .ManyToMany(...)"]
            );
        }
    }

    private void CheckInverseSide(string collection, Declared declared)
    {
        const string Derived = "is the inverse side, which takes ";

        ReportIfDeclared(
            declared,
            MappingDiagnostics.InvalidManyToManyTable,
            [collection, Derived + ".Table(...) and .Schema(...) from the owning field"],
            TorporNames.Table,
            TorporNames.Schema
        );

        ReportIfDeclared(
            declared,
            MappingDiagnostics.InvalidManyToManyKeys,
            [collection, Derived + ".Key(...) and .ManyToMany(...) from the owning field"],
            TorporNames.Key,
            TorporNames.ManyToMany
        );

        ReportIfDeclared(
            declared,
            MappingDiagnostics.InvalidManyToManyColumn,
            [collection, Derived + ".TenantColumn(...) from the owning field"],
            TorporNames.TenantColumn
        );

        ReportIfDeclared(
            declared,
            MappingDiagnostics.InvalidManyToManyOptimisticLock,
            [collection, "cannot be declared on the inverse side, which writes nothing"],
            TorporNames.OptimisticLock
        );

        if ((declared.Cascade & CascadeFlags.Persist) != 0)
        {
            report(
                MappingDiagnostics.UnsupportedManyToManyCascade,
                declared.Calls[TorporNames.Cascade],
                [collection, "cannot include Persist on the inverse side, which writes no join row"]
            );
        }
    }

    private void ReportIfDeclared(
        Declared declared,
        DiagnosticDescriptor descriptor,
        string[] arguments,
        params string[] modifiers
    )
    {
        var found = modifiers.FirstOrDefault(declared.Has);

        if (found is not null)
        {
            report(descriptor, declared.Calls[found], arguments);
        }
    }

    private Optional<object?> ConstantOf(Call call, string parameter)
    {
        var argument = DslArgument.For(call.Syntax, call.Method, parameter);

        return argument is null ? default : model.GetConstantValue(argument, cancellation);
    }

    private string? SchemaOrTenantColumnOf(Call call, string parameter, string collection) =>
        NameOf(
            call,
            parameter,
            MappingDiagnostics.InvalidManyToManyColumn,
            collection,
            $"must pass a non-empty compile-time constant to .{call.Method.Name}(...)"
        );

    private string? NameOf(
        Call call,
        string parameter,
        DiagnosticDescriptor descriptor,
        string collection,
        string problem
    )
    {
        if (ConstantOf(call, parameter).Value is string name && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        report(descriptor, call.Syntax, [collection, problem]);

        return null;
    }

    private EquatableArray<string> ColumnsOf(Call call)
    {
        var names = call
            .Syntax.ArgumentList.Arguments.Select(argument =>
                model.GetConstantValue(argument.Expression, cancellation).Value as string
            )
            .ToList();

        if (names.Count > 0 && names.All(name => !string.IsNullOrWhiteSpace(name)))
        {
            return EquatableArray.From(names.OfType<string>());
        }

        report(MappingDiagnostics.InvalidColumnList, call.Syntax, [call.Method.Name]);

        return default;
    }

    private int CascadeOf(Call call, string collection)
    {
        if (ConstantOf(call, TorporNames.StylesParameter).Value is not int styles)
        {
            report(
                MappingDiagnostics.UnsupportedManyToManyCascade,
                call.Syntax,
                [collection, "must be a compile-time constant of Cascade"]
            );

            return 0;
        }

        if (styles is 0 or CascadeFlags.Persist)
        {
            return styles;
        }

        report(
            MappingDiagnostics.UnsupportedManyToManyCascade,
            call.Syntax,
            [
                collection,
                "must be Cascade.None or Cascade.Persist: targets are shared between owners",
            ]
        );

        return 0;
    }

    private int BatchSizeOf(Call call, string collection)
    {
        if (ConstantOf(call, TorporNames.SizeParameter).Value is int size and >= 1)
        {
            return size;
        }

        report(MappingDiagnostics.ManyToManyBatchSize, call.Syntax, [collection]);

        return 1;
    }

    private bool OptimisticLockOf(Call call, string collection)
    {
        if (ConstantOf(call, TorporNames.EnabledParameter).Value is bool enabled)
        {
            return enabled;
        }

        report(
            MappingDiagnostics.InvalidManyToManyOptimisticLock,
            call.Syntax,
            [collection, "must be a compile-time constant bool"]
        );

        return true;
    }

    /// <summary>One DSL call and the method it binds to.</summary>
    internal readonly record struct Call(InvocationExpressionSyntax Syntax, IMethodSymbol Method);

    private sealed class Declared
    {
        /// <summary>The modifiers written, by name, whether or not their argument could be read.</summary>
        public Dictionary<string, InvocationExpressionSyntax> Calls { get; } =
            new(StringComparer.Ordinal);

        public string? Schema { get; set; }

        public string? Table { get; set; }

        public string? TenantColumn { get; set; }

        public string? InverseField { get; set; }

        public EquatableArray<string> OwnerKey { get; set; }

        public EquatableArray<string> TargetKey { get; set; }

        public int Cascade { get; set; }

        public int BatchSize { get; set; } = 1;

        public bool OptimisticLock { get; set; } = true;

        public bool Has(string modifier) => Calls.ContainsKey(modifier);
    }
}
