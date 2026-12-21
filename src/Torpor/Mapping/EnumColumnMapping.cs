using System;

namespace Torpor.Mapping;

/// <summary>
/// How an enum column is stored (ADR-0021): as an integer (the default, NHibernate's), as text, or as
/// a native PostgreSQL enum. The methods exist only on enum columns, for the enum and its nullable
/// form, and like the rest of the mapping DSL they are read by the generator and never run.
/// A column with none of them is stored as an integer. They cannot be combined with each other or
/// with <c>ConvertedBy</c>.
/// </summary>
/// <remarks>
/// <para>
/// <b>The stored names are not always the member names.</b> The default policy,
/// <see cref="EnumNaming.PascalCase"/>, re-splits and re-joins the words of a member name, so
/// <c>HTTPError</c> is stored as <c>HttpError</c>. To store the C# member name exactly, pass
/// <see cref="EnumNaming.AsDeclared"/>. This holds for text and for the labels of a native enum alike.
/// </para>
/// <para>
/// <b>One enum, one storage per session factory.</b> Mapped columns may store one enum in different
/// ways, but a parameter, scalar or DTO member of that enum then has two registered storages, and
/// using it throws an ambiguity error naming both. Keep one storage per enum across the mappings of
/// a factory.
/// </para>
/// </remarks>
public static class EnumColumnMapping
{
    /// <summary>Stores the enum as its integer value (the default): <c>smallint</c>, <c>integer</c> or <c>bigint</c> by its underlying type.</summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum> AsInteger<TEnum>(this ColumnMapping<TEnum> column)
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable enum as its integer value; NULL stays NULL.</summary>
    /// <typeparam name="TEnum">The enum.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum?> AsInteger<TEnum>(this ColumnMapping<TEnum?> column)
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>
    /// Stores the enum as text: the name of the member by a naming policy (NHibernate's
    /// <c>EnumStringType</c>). The default policy can change the name (<c>HTTPError</c> is stored as
    /// <c>HttpError</c>); <see cref="EnumNaming.AsDeclared"/> stores the member name exactly.
    /// </summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="naming">The naming policy, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum> AsString<TEnum>(
        this ColumnMapping<TEnum> column,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable enum as text, by a naming policy; NULL stays NULL.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="naming">The naming policy, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum?> AsString<TEnum>(
        this ColumnMapping<TEnum?> column,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores the enum as text with the name given to each member.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="names">
    /// A lambda whose body is a chain of <c>names.Name(member, "text")</c> calls, naming every member once.
    /// </param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum> AsString<TEnum>(
        this ColumnMapping<TEnum> column,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable enum as text with the name given to each member; NULL stays NULL.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="names">
    /// A lambda whose body is a chain of <c>names.Name(member, "text")</c> calls, naming every member once.
    /// </param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum?> AsString<TEnum>(
        this ColumnMapping<TEnum?> column,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>
    /// Stores the enum as a native PostgreSQL enum type whose labels are the member names by a naming
    /// policy (<c>HTTPError</c> is labelled <c>HttpError</c> by the default;
    /// <see cref="EnumNaming.AsDeclared"/> labels the member name exactly).
    /// </summary>
    /// <remarks>
    /// The type must exist before the application's data source first connects: Npgsql knows only the
    /// types that existed then. <c>EnumDdlScript.For(catalog.EnumColumns, dialect)</c> gives the
    /// <c>CREATE TYPE</c> text. The type name is spelled one way: <c>mood</c> and <c>public.mood</c>
    /// are two names to Torpor.
    /// </remarks>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeName">
    /// The unquoted type name, exact case, optionally schema-qualified (<c>billing.order_status</c>), as a literal or constant.
    /// </param>
    /// <param name="naming">The naming policy of the labels, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum> AsNativeEnum<TEnum>(
        this ColumnMapping<TEnum> column,
        string typeName,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable enum as a native PostgreSQL enum type; NULL stays NULL.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeName">The unquoted type name, optionally schema-qualified.</param>
    /// <param name="naming">The naming policy of the labels, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum?> AsNativeEnum<TEnum>(
        this ColumnMapping<TEnum?> column,
        string typeName,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores the enum as a native PostgreSQL enum type with the label given to each member.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeName">The unquoted type name, optionally schema-qualified.</param>
    /// <param name="names">A lambda whose body is a chain of <c>names.Name(member, "label")</c> calls, naming every member once.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum> AsNativeEnum<TEnum>(
        this ColumnMapping<TEnum> column,
        string typeName,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores a nullable enum as a native PostgreSQL enum type with the label given to each member.</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="column">The mapped column.</param>
    /// <param name="typeName">The unquoted type name, optionally schema-qualified.</param>
    /// <param name="names">A lambda whose body is a chain of <c>names.Name(member, "label")</c> calls, naming every member once.</param>
    /// <returns>The same column, for further modifiers.</returns>
    public static ColumnMapping<TEnum?> AsNativeEnum<TEnum>(
        this ColumnMapping<TEnum?> column,
        string typeName,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores an enum discriminator as its integer value (the default, ADR-0034).</summary>
    /// <typeparam name="TEnum">The enum discriminator type.</typeparam>
    /// <param name="discriminator">The discriminator column.</param>
    /// <returns>The same discriminator, for further modifiers.</returns>
    public static DiscriminatorMapping<TEnum> AsInteger<TEnum>(
        this DiscriminatorMapping<TEnum> discriminator
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores an enum discriminator as text using a naming policy (ADR-0021, ADR-0034).</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="discriminator">The discriminator column.</param>
    /// <param name="naming">The naming policy, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same discriminator, for further modifiers.</returns>
    public static DiscriminatorMapping<TEnum> AsString<TEnum>(
        this DiscriminatorMapping<TEnum> discriminator,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores an enum discriminator as text with the name given to each member (ADR-0021, ADR-0034).</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="discriminator">The discriminator column.</param>
    /// <param name="names">A lambda whose body is a chain of <c>names.Name(member, "text")</c> calls, naming every member once.</param>
    /// <returns>The same discriminator, for further modifiers.</returns>
    public static DiscriminatorMapping<TEnum> AsString<TEnum>(
        this DiscriminatorMapping<TEnum> discriminator,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores an enum discriminator as a native PostgreSQL enum type using a naming policy (ADR-0021, ADR-0034).</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="discriminator">The discriminator column.</param>
    /// <param name="typeName">The unquoted type name, optionally schema-qualified.</param>
    /// <param name="naming">The naming policy of the labels, a constant; <see cref="EnumNaming.PascalCase"/> by default.</param>
    /// <returns>The same discriminator, for further modifiers.</returns>
    public static DiscriminatorMapping<TEnum> AsNativeEnum<TEnum>(
        this DiscriminatorMapping<TEnum> discriminator,
        string typeName,
        EnumNaming naming = EnumNaming.PascalCase
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();

    /// <summary>Stores an enum discriminator as a native PostgreSQL enum type with the label given to each member (ADR-0021, ADR-0034).</summary>
    /// <typeparam name="TEnum">The enum; not a <c>[Flags]</c> enum, and no two members share a value.</typeparam>
    /// <param name="discriminator">The discriminator column.</param>
    /// <param name="typeName">The unquoted type name, optionally schema-qualified.</param>
    /// <param name="names">A lambda whose body is a chain of <c>names.Name(member, "label")</c> calls, naming every member once.</param>
    /// <returns>The same discriminator, for further modifiers.</returns>
    public static DiscriminatorMapping<TEnum> AsNativeEnum<TEnum>(
        this DiscriminatorMapping<TEnum> discriminator,
        string typeName,
        Action<EnumNames<TEnum>> names
    )
        where TEnum : struct, Enum => throw MappingIsCompiled.Error();
}
