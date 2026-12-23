using Torpor.Generators.Mapping;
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
/// <see cref="IsEnum"/> that its values are an enum's, however they are stored, with the names of
/// its constants and their values in <see cref="EnumMembers"/>.
/// </summary>
internal sealed record ContextColumn(
    string Name,
    string ValueType,
    bool IsComparable,
    int Ordinal,
    string? ComponentMember,
    string? ComponentField,
    string? NonComparabilityReason = null,
    bool IsNullable = false,
    bool IsEnum = false,
    EquatableArray<EnumConstant> EnumMembers = default
)
{
    private const string GlobalPrefix = "global::";

    /// <summary>The type a value compared with the column has: the column's, without its nullability.</summary>
    public string ComparedType => ValueType.TrimEnd('?');

    /// <summary>The compared type as messages name it: <c>Shop.OrderStatus</c>, <c>decimal</c>.</summary>
    public string ComparedTypeDisplay => ComparedType.Replace(GlobalPrefix, "");

    /// <summary>The member path a query writes for the column: <c>Status</c>, or <c>Total.Amount</c> for a field of a component.</summary>
    public string Path => ComponentMember is null ? Name : $"{ComponentMember}.{ComponentField}";
}
