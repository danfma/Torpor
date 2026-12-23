using Torpor.Generators.Mapping.Enums;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// One physical column of an entity, as the generated <c>&lt;Stem&gt;Columns</c> names it:
/// its name there (<c>Status</c>, <c>CustomerId</c>, <c>TotalAmount</c>), the type its values
/// have, as generated code names it, whether it can be compared (a database-generated version has
/// no descriptor, ADR-0016) and its ordinal in the entity's shape. A field of a component also
/// says the member that holds the component and its own name in it (<c>Total</c> and
/// <c>Amount</c>), which is how a query writes its path. <see cref="IsNullable"/> says a row may
/// hold NULL in it, which <see cref="ValueType"/> does not keep for a reference type, and
/// <see cref="EnumMembers"/> holds the constants of the enum its values are, however they are
/// stored; null for any other type. <see cref="Storage"/> says whether the column holds its values
/// as they are.
/// </summary>
internal sealed record ContextColumn(
    string Name,
    string ValueType,
    bool IsComparable,
    int Ordinal,
    string? ComponentMember,
    string? ComponentField,
    string? NonComparabilityReason,
    bool IsNullable,
    EquatableArray<EnumConstant>? EnumMembers,
    ColumnStorage Storage = ColumnStorage.AsIs
)
{
    private const string GlobalPrefix = "global::";

    /// <summary>
    /// The type facts of a function's result, which is no column: it has a name for messages and a
    /// type, and no place in the row. Whether it may be null is not said by these facts but by
    /// <c>Subject.NullColumn</c>.
    /// </summary>
    public static ContextColumn ForResult(string written, string type) =>
        new(
            Name: written,
            ValueType: type,
            IsComparable: true,
            Ordinal: -1,
            ComponentMember: null,
            ComponentField: null,
            NonComparabilityReason: null,
            IsNullable: false,
            EnumMembers: null
        );

    /// <summary>The type a value compared with the column has: the column's, without its nullability.</summary>
    public string ComparedType => ValueType.TrimEnd('?');

    /// <summary>The compared type as messages name it: <c>Shop.OrderStatus</c>, <c>decimal</c>.</summary>
    public string ComparedTypeDisplay => ComparedType.Replace(GlobalPrefix, "");

    /// <summary>Whether it is stored through a conversion, of the enum mapping or of a converter.</summary>
    public bool IsConverted => Storage != ColumnStorage.AsIs;

    /// <summary>Whether its values are an enum's.</summary>
    public bool IsEnum => EnumMembers is not null;

    /// <summary>The compared type without its namespace, as a query may write it: <c>OrderStatus</c>.</summary>
    public string ShortTypeName =>
        ComparedTypeDisplay.Substring(ComparedTypeDisplay.LastIndexOf('.') + 1);

    /// <summary>The member path a query writes for the column: <c>Status</c>, or <c>Total.Amount</c> for a field of a component.</summary>
    public string Path => ComponentMember is null ? Name : $"{ComponentMember}.{ComponentField}";
}
