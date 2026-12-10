using System.Globalization;
using System.Linq;
using System.Text;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>How an enum column is stored (ADR-0021).</summary>
internal enum EnumStorageKind
{
    Integer,
    String,
    Native,
}

/// <summary>One declared member of an enum: its name, its value and the name stored for it, if text.</summary>
internal sealed record EnumMemberMap(string Name, long Value, string? StoredName);

/// <summary>
/// How one enum is stored by one column, with every name computed: the unit the generated converter
/// is made of, registered in <c>AddTo</c> and shared by every column that stores the enum the same
/// way. Only strings and value types, so the pipeline compares it by value.
/// </summary>
internal sealed record EnumStorage(
    EnumStorageKind Kind,
    string EnumType,
    string EnumDisplay,
    string ProviderType,
    EquatableArray<EnumMemberMap> Members,
    bool IsFlags,
    string? DatabaseType,
    string ConverterNamespace
)
{
    /// <summary>Whether the provider type is <see cref="string"/>: text and native storage.</summary>
    public bool IsText => Kind != EnumStorageKind.Integer;

    /// <summary>
    /// What identifies the storage, whatever policy produced it: the kind, the native type, and the
    /// stored name or declared value of every member (<c>string:Draft,Placed</c>, <c>int32:0,1,2</c>,
    /// <c>int32:flags:7</c>, <c>native:billing.mood:Happy,Sad</c>). The registration claims by it.
    /// </summary>
    public string StorageKey =>
        Kind switch
        {
            EnumStorageKind.String => "string:" + StoredNames,
            EnumStorageKind.Native => $"native:{DatabaseType}:{StoredNames}",
            _ when IsFlags => $"{ProviderName}:flags:{Mask}",
            _ => $"{ProviderName}:{string.Join(",", DeclaredValues)}",
        };

    /// <summary>The stored names in declaration order; empty for integer storage.</summary>
    public string[] Labels =>
        [
            .. Members
                .Where(member => member.StoredName is not null)
                .Select(member => member.StoredName!),
        ];

    /// <summary>The distinct declared values, ascending.</summary>
    public long[] DeclaredValues =>
        [.. Members.Select(member => member.Value).Distinct().OrderBy(v => v)];

    /// <summary>The bitwise OR of every declared value.</summary>
    public long Mask => Members.Aggregate(0L, (mask, member) => mask | member.Value);

    /// <summary>The generated converter: the enum's name, the storage kind and a hash of the storage.</summary>
    public string TypeName =>
        $"{Sanitized(EnumDisplay)}_{KindWord}_{StableHash.Of(StorageKey + EnumType).ToString("x8", CultureInfo.InvariantCulture)}";

    /// <summary>The converter as generated code names it.</summary>
    public string ConverterType => $"global::{ConverterNamespace}.{TypeName}";

    /// <summary>The generated file name.</summary>
    public string HintName => $"Torpor.Enums.{TypeName}.g.cs";

    private string StoredNames => string.Join(",", Labels);

    private string ProviderName =>
        ProviderType switch
        {
            "short" => "int16",
            "long" => "int64",
            _ => "int32",
        };

    private string KindWord =>
        Kind switch
        {
            EnumStorageKind.String => "AsString",
            EnumStorageKind.Native => "AsNativeEnum",
            _ => "AsInteger",
        };

    private static string Sanitized(string display)
    {
        var text = new StringBuilder();

        foreach (var character in display)
        {
            text.Append(char.IsLetterOrDigit(character) || character == '_' ? character : '_');
        }

        return text.ToString();
    }
}

/// <summary>One enum column as the constraint DDL sees it, with every name computed (ADR-0021, Decision 9).</summary>
internal sealed record EnumColumnEntry(
    EnumStorageKind Kind,
    bool IsFlags,
    string? Schema,
    string Table,
    string Column,
    string Name,
    EquatableArray<string> Labels,
    EquatableArray<long> Values
)
{
    /// <summary>The DDL definition of a column that stores an enum as <paramref name="storage"/>.</summary>
    public static EnumColumnEntry Of(MappedTable table, string column, EnumStorage storage) =>
        new(
            storage.Kind,
            storage.IsFlags,
            table.Schema,
            table.Name,
            column,
            storage.Kind == EnumStorageKind.Native
                ? storage.DatabaseType!
                : EnumConstraintName.For(table.Name, column),
            EquatableArray.From(storage.Labels),
            EquatableArray.From(ConstraintValues(storage))
        );

    private static long[] ConstraintValues(EnumStorage storage) =>
        storage.Kind != EnumStorageKind.Integer ? []
        : storage.IsFlags ? [storage.Mask]
        : storage.DeclaredValues;
}
