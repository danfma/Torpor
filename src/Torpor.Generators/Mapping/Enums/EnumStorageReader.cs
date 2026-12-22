using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Mapping.Reading;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// Reads how one enum column is stored (ADR-0021): the <c>AsInteger</c>, <c>AsString</c> and
/// <c>AsNativeEnum</c> calls of the DSL, or the integer default of a column that names none. It
/// computes every stored name at compile time, reports what it refuses (TORP0064 to TORP0067, TORP0102 to TORP0107) and
/// returns null for it, so the mapping still reads on and the rest of the generated code compiles.
/// </summary>
internal sealed class EnumStorageReader
{
    public const string AsInteger = "AsInteger";
    public const string AsString = "AsString";
    public const string AsNativeEnum = "AsNativeEnum";

    private const string NamingParameter = "naming";
    private const string NamesParameter = "names";
    private const string TypeNameParameter = "typeName";
    private const string NameMethod = "Name";
    private const int PostgreSqlIdentifierBytes = 63;

    private const string UnreadableReason =
        "the lambda must be a chain of names.Name(member, \"text\") calls with constant arguments";

    private readonly SemanticModel _model;
    private readonly string _converterNamespace;
    private readonly CancellationToken _cancellation;
    private readonly Action<DiagnosticDescriptor, SyntaxNode, string[]> _report;

    public EnumStorageReader(
        SemanticModel model,
        string converterNamespace,
        Action<DiagnosticDescriptor, SyntaxNode, string[]> report,
        CancellationToken cancellation
    )
    {
        _model = model;
        _converterNamespace = converterNamespace;
        _cancellation = cancellation;
        _report = report;
    }

    /// <summary>The enum of a field type (<c>Status</c> or <c>Status?</c>); null for any other type.</summary>
    public static INamedTypeSymbol? EnumOf(ITypeSymbol fieldType)
    {
        var type =
            fieldType.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T
                ? ((INamedTypeSymbol)fieldType).TypeArguments[0]
                : fieldType;

        return type is INamedTypeSymbol { TypeKind: TypeKind.Enum } named ? named : null;
    }

    /// <summary>The integer storage of a column that names none (NHibernate's default).</summary>
    /// <returns>The conversion, or null (reported) for a <c>ulong</c>-backed enum.</returns>
    public ColumnConversion? Default(INamedTypeSymbol enumType, SyntaxNode at) =>
        Integer(enumType, at);

    /// <summary>The storage a DSL call declares.</summary>
    /// <returns>The conversion, or null (reported) when the call is refused.</returns>
    public ColumnConversion? Read(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        INamedTypeSymbol enumType
    ) =>
        method.Name switch
        {
            AsInteger => Integer(enumType, call),
            AsString => Text(call, method, enumType, nativeType: null),
            _ => Native(call, method, enumType),
        };

    private EnumConversion? Integer(INamedTypeSymbol enumType, SyntaxNode at)
    {
        var provider = ProviderOf(enumType);

        if (provider is null)
        {
            _report(MappingDiagnostics.UnsignedLongEnum, at, [TypeDisplay.Readable(enumType)]);

            return null;
        }

        var members = Members(enumType);

        // A flags enum with no member accepts only 0; any other enum with none accepts nothing.
        if (members.Count == 0 && !IsFlags(enumType))
        {
            _report(MappingDiagnostics.EmptyEnum, at, [TypeDisplay.Readable(enumType)]);

            return null;
        }

        var mapped = EquatableArray.From(
            members.Select(member => new EnumMemberMap(member.Name, member.Value, null))
        );

        EnumStorage storage = IsFlags(enumType)
            ? new FlagsEnumStorage(
                TypeDisplay.Qualified(enumType),
                TypeDisplay.Readable(enumType),
                mapped,
                _converterNamespace,
                provider
            )
            : new IntegerEnumStorage(
                TypeDisplay.Qualified(enumType),
                TypeDisplay.Readable(enumType),
                mapped,
                _converterNamespace,
                provider
            );

        return new EnumConversion(storage);
    }

    private EnumConversion? Native(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        INamedTypeSymbol enumType
    )
    {
        var typeName = NativeTypeName(call, method);

        return typeName is null ? null : Text(call, method, enumType, typeName);
    }

    private EnumConversion? Text(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        INamedTypeSymbol enumType,
        string? nativeType
    )
    {
        var display = TypeDisplay.Readable(enumType);
        var members = Members(enumType);

        if (IsFlags(enumType))
        {
            _report(MappingDiagnostics.FlagsAsText, call, [display, method.Name]);

            return null;
        }

        if (members.Count == 0)
        {
            _report(MappingDiagnostics.EmptyEnum, call, [display]);

            return null;
        }

        if (SameValueMembers(members) is { } clash)
        {
            _report(MappingDiagnostics.SameValueMembers, call, [display, clash, method.Name]);

            return null;
        }

        if (NamesOf(call, method, members) is not { } names)
        {
            return null;
        }

        if (!AreValid(call, names, display, isNative: nativeType is not null))
        {
            return null;
        }

        var named = EquatableArray.From(
            members.Select(
                (member, index) => new EnumMemberMap(member.Name, member.Value, names[index])
            )
        );

        var qualified = TypeDisplay.Qualified(enumType);

        EnumStorage storage = nativeType is null
            ? new TextEnumStorage(qualified, display, named, _converterNamespace)
            : new NativeEnumStorage(qualified, display, named, _converterNamespace, nativeType);

        return new EnumConversion(storage);
    }

    private string[]? NamesOf(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        List<(string Name, long Value)> members
    )
    {
        var namesArgument = DslArgument.For(call, method, NamesParameter);

        if (namesArgument is not null)
        {
            return CustomNames(call, namesArgument, members);
        }

        var policy = PolicyOf(call, method);

        return policy is null
            ? null
            : [.. members.Select(member => EnumNamePolicy.Apply(policy.Value, member.Name))];
    }

    private NamingPolicy? PolicyOf(InvocationExpressionSyntax call, IMethodSymbol method)
    {
        var argument = DslArgument.For(call, method, NamingParameter);

        if (argument is null)
        {
            return NamingPolicy.PascalCase;
        }

        var constant = _model.GetConstantValue(argument, _cancellation);

        if (constant is not { HasValue: true, Value: { } value })
        {
            _report(MappingDiagnostics.NonConstantName, call, [method.Name]);

            return null;
        }

        var number = Convert.ToInt32(value, CultureInfo.InvariantCulture);

        if (!EnumNamePolicy.IsKnown(number))
        {
            _report(
                MappingDiagnostics.UnknownNamingPolicy,
                call,
                [number.ToString(CultureInfo.InvariantCulture)]
            );

            return null;
        }

        return (NamingPolicy)number;
    }

    /// <summary>
    /// The names of <c>names =&gt; names.Name(Status.Draft, "draft").Name(…)</c>, in the order of the
    /// members; null (reported, TORP0104) when the lambda is not that chain or does not name every
    /// member once.
    /// </summary>
    private string[]? CustomNames(
        InvocationExpressionSyntax call,
        ExpressionSyntax argument,
        List<(string Name, long Value)> members
    )
    {
        var pairs = NamedPairs(argument);

        if (pairs is null)
        {
            _report(MappingDiagnostics.UnreadableEnumNames, call, [UnreadableReason]);

            return null;
        }

        var names = new string?[members.Count];
        var ok = true;

        foreach (var (member, text) in pairs)
        {
            var index = members.FindIndex(candidate => candidate.Value == member);

            if (index < 0 || names[index] is not null)
            {
                _report(
                    MappingDiagnostics.UnreadableEnumNames,
                    call,
                    [
                        index < 0
                            ? "a name is given for a value that is not a member"
                            : $"member '{members[index].Name}' is named twice",
                    ]
                );

                ok = false;

                continue;
            }

            names[index] = text;
        }

        var missing = members.Where((member, index) => names[index] is null).ToList();

        foreach (var member in missing)
        {
            _report(
                MappingDiagnostics.UnreadableEnumNames,
                call,
                [$"member '{member.Name}' has no name"]
            );

            ok = false;
        }

        return ok ? [.. names.Select(name => name!)] : null;
    }

    /// <summary>The (member value, text) pairs of the chain, in call order; null when it is not a chain of constants.</summary>
    private List<(long Member, string Text)>? NamedPairs(ExpressionSyntax argument)
    {
        if (DslLambda.Of(argument) is not { ExpressionBody: { } body } lambda)
        {
            return null;
        }

        var pairs = new List<(long, string)>();
        var current = body;

        while (
            current
                is InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax
                    {
                        Name.Identifier.ValueText: NameMethod
                    } access,
                    ArgumentList.Arguments: { Count: 2 } arguments,
                }
        )
        {
            var member = _model.GetConstantValue(arguments[0].Expression, _cancellation);
            var text = _model.GetConstantValue(arguments[1].Expression, _cancellation);

            if (
                member is not { HasValue: true, Value: { } value }
                || text is not { HasValue: true, Value: string name }
            )
            {
                return null;
            }

            pairs.Insert(0, (ValueOf(value), name));
            current = access.Expression;
        }

        return
            current is IdentifierNameSyntax identifier
            && identifier.Identifier.ValueText == lambda.Parameter
            ? pairs
            : null;
    }

    /// <summary>Whether every name is usable: not empty, unique, and for a native enum within PostgreSQL's limit.</summary>
    private bool AreValid(
        InvocationExpressionSyntax call,
        string[] names,
        string display,
        bool isNative
    )
    {
        var valid = true;

        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                _report(MappingDiagnostics.UnusableEnumName, call, [display, "an empty name"]);

                valid = false;
            }
            else if (isNative && Encoding.UTF8.GetByteCount(name) > PostgreSqlIdentifierBytes)
            {
                _report(MappingDiagnostics.LongNativeLabel, call, [display, name]);

                valid = false;
            }
        }

        var repeated = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .GroupBy(name => name, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);

        foreach (var group in repeated)
        {
            _report(
                MappingDiagnostics.UnusableEnumName,
                call,
                [display, $"the name '{group.Key}' for more than one member"]
            );

            valid = false;
        }

        return valid;
    }

    private string? NativeTypeName(InvocationExpressionSyntax call, IMethodSymbol method)
    {
        var argument = DslArgument.For(call, method, TypeNameParameter);

        var constant = argument is null
            ? default
            : _model.GetConstantValue(argument, _cancellation);

        if (constant is not { HasValue: true, Value: string name })
        {
            _report(MappingDiagnostics.NonConstantName, call, [method.Name]);

            return null;
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            _report(MappingDiagnostics.EmptyName, call, [method.Name]);

            return null;
        }

        if (!IsTypeName(name))
        {
            _report(MappingDiagnostics.InvalidNativeTypeName, call, [name]);

            return null;
        }

        return name;
    }

    /// <summary>An unquoted name or <c>schema.name</c>: no quote, white space or control character, no empty part, and each part within PostgreSQL's 63 bytes.</summary>
    private static bool IsTypeName(string name)
    {
        var parts = name.Split('.');

        return parts.Length <= 2
            && parts.All(part =>
                part.Length > 0
                && Encoding.UTF8.GetByteCount(part) <= PostgreSqlIdentifierBytes
                && part.All(character =>
                    !char.IsWhiteSpace(character)
                    && !char.IsControl(character)
                    && character is not ('"' or '\'' or '`')
                )
            );
    }

    /// <summary>The provider type of the enum's underlying type, or null for <c>ulong</c>, which no integer column holds.</summary>
    private static string? ProviderOf(INamedTypeSymbol enumType) =>
        enumType.EnumUnderlyingType?.SpecialType switch
        {
            SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_Int16 =>
                "short",
            SpecialType.System_UInt16 or SpecialType.System_Int32 => "int",
            SpecialType.System_UInt32 or SpecialType.System_Int64 => "long",
            _ => null,
        };

    private static bool IsFlags(INamedTypeSymbol enumType) =>
        enumType
            .GetAttributes()
            .Any(attribute =>
                attribute.AttributeClass
                    is {
                        Name: "FlagsAttribute",
                        ContainingNamespace:
                        { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                    }
            );

    private static List<(string Name, long Value)> Members(INamedTypeSymbol enumType) =>
        [
            .. enumType
                .GetMembers()
                .OfType<IFieldSymbol>()
                .Where(field => field.IsConst && field.HasConstantValue)
                .Select(field => (field.Name, ValueOf(field.ConstantValue!))),
        ];

    /// <summary>The name of the first pair of members that share a value, or null.</summary>
    private static string? SameValueMembers(List<(string Name, long Value)> members)
    {
        var group = members.GroupBy(member => member.Value).FirstOrDefault(g => g.Count() > 1);

        return group is null ? null : string.Join(" and ", group.Select(member => member.Name));
    }

    /// <summary>The number of a constant of an enum, a <c>ulong</c> above the range of <c>long</c> wrapping.</summary>
    public static long ValueOf(object constant) =>
        constant is ulong unsigned
            ? unchecked((long)unsigned)
            : Convert.ToInt64(constant, CultureInfo.InvariantCulture);
}
