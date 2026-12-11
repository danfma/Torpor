using System;

namespace Torpor.Sql;

/// <summary>
/// What a mapping says about one column, for comparing it with the database (ADR-0029): its name,
/// the provider type exchanged with the driver, whether the member accepts NULL, and the database
/// type the binder names for it, when it names one. Dialect-neutral and immutable.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code:</b> the generated persistence lists one per shape column
/// (<c>IEntityPersistence.ColumnDefinitions</c>). Before 1.0 any release may break the constructor,
/// recorded as <c>feat!:</c>, and user assemblies are rebuilt.
/// </remarks>
public sealed class ColumnDefinition
{
    /// <summary>Describes a column.</summary>
    /// <param name="name">The column, unquoted.</param>
    /// <param name="providerType">
    /// The type the driver reads and writes: the converter's provider type when there is one,
    /// <see cref="string"/> for a <c>jsonb</c> document and a native enum, an integer for an enum
    /// stored as a number, <see cref="uint"/> for <c>xmin</c>. Never a <see cref="Nullable{T}"/>.
    /// </param>
    /// <param name="isNullable">Whether the member accepts NULL (a nullable value or reference).</param>
    /// <param name="databaseType">
    /// The database type the binder names for the column's parameters (<c>jsonb</c>, a native
    /// enum's <c>schema.name</c>), or <see langword="null"/> when it names none.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="name"/> is blank, <paramref name="providerType"/> is a
    /// <see cref="Nullable{T}"/>, or <paramref name="databaseType"/> is not a type name.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="providerType"/> is null.</exception>
    public ColumnDefinition(
        string name,
        Type providerType,
        bool isNullable,
        string? databaseType = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(providerType);

        if (Nullable.GetUnderlyingType(providerType) is not null)
        {
            throw new ArgumentException(
                $"The provider type of column '{name}' is '{providerType}'; name the underlying type and say the column is nullable instead.",
                nameof(providerType)
            );
        }

        Name = name;
        ProviderType = providerType;
        IsNullable = isNullable;
        DatabaseType = databaseType is null ? null : DatabaseTypeName.From(databaseType);
    }

    private ColumnDefinition(
        string name,
        Type providerType,
        bool isNullable,
        DatabaseTypeName? databaseType
    )
    {
        Name = name;
        ProviderType = providerType;
        IsNullable = isNullable;
        DatabaseType = databaseType;
    }

    /// <summary>Gets the column name, unquoted.</summary>
    public string Name { get; }

    /// <summary>Gets the type the driver reads and writes.</summary>
    public Type ProviderType { get; }

    /// <summary>Gets whether the member accepts NULL.</summary>
    public bool IsNullable { get; }

    /// <summary>Gets the database type the binder names, or <see langword="null"/> when it names none.</summary>
    public DatabaseTypeName? DatabaseType { get; }

    /// <summary>
    /// The definition of another column that holds the same values: the owner key a key-owning
    /// collection adds to its child's table holds the owner's key (ADR-0019).
    /// </summary>
    /// <param name="name">The other column.</param>
    /// <param name="isNullable">Whether that column's values may be null.</param>
    /// <returns>The definition, with this one's provider and database types.</returns>
    internal ColumnDefinition For(string name, bool isNullable) =>
        new(name, ProviderType, isNullable, DatabaseType);

    /// <summary>Returns the name and the provider type, for messages.</summary>
    /// <returns>The text.</returns>
    public override string ToString() =>
        $"{Name} ({ProviderType}{(IsNullable ? ", nullable" : "")})";
}
