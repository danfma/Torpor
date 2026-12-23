using System;
using System.Data.Common;

namespace Torpor.Sql.Binding;

/// <summary>
/// Adds typed values to the parameter collection of a command, or of one command of a batch, as
/// driver parameters. Implementations are generic all the way down so a value never boxes before
/// the driver; a driver without generic parameters boxes inside its own binder and documents it
/// there.
/// </summary>
/// <remarks>
/// It binds into a <see cref="DbParameterCollection"/> rather than a <see cref="DbCommand"/>, so
/// one path serves both a <see cref="DbCommand"/> and a <see cref="DbBatchCommand"/>, whose
/// collections share that type. Placeholders number the parameters of one collection only.
/// </remarks>
public interface IParameterBinder
{
    /// <summary>Gets the placeholder style the driver understands.</summary>
    PlaceholderStyle Placeholders { get; }

    /// <summary>Appends a parameter holding <paramref name="value"/>.</summary>
    /// <typeparam name="T">The provider type of the value; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="value">The value.</param>
    void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull;

    /// <summary>Appends a NULL parameter for a column of provider type <typeparamref name="T"/>.</summary>
    /// <remarks>
    /// The NULL is typed when the driver can type it from <typeparamref name="T"/>; otherwise it may
    /// stay untyped: every placeholder of the entity statements is assigned to or compared with a
    /// column, a context from which the database infers the type. Each binder documents its strategy.
    /// </remarks>
    /// <typeparam name="T">The provider type of the column the NULL is written to; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    void AddNull<T>(DbParameterCollection parameters)
        where T : notnull;

    /// <summary>Appends one parameter holding an array of provider values.</summary>
    /// <remarks>
    /// The statement compares a column with the array (<see cref="Syntax.InArrayPredicate"/>). The
    /// binder owns <paramref name="values"/> afterwards: the caller does not change it.
    /// </remarks>
    /// <typeparam name="T">The provider type of an element; never nullable.</typeparam>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="values">The elements; an empty array matches nothing.</param>
    void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull;

    /// <summary>
    /// Appends one text parameter that names the database type it is written as, for a column whose
    /// type the database does not infer from text: a native enum (ADR-0021), or a JSON document
    /// written as <c>jsonb</c> (ADR-0027).
    /// </summary>
    /// <remarks>
    /// The core carries only a provider-neutral type name; what it means (casting, quoting, how the
    /// type is found) is the driver's. The name is the unquoted type name, as the application
    /// declared it, optionally qualified by its schema.
    /// </remarks>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="value">The text, such as the label of an enum member or a serialized document; never null.</param>
    /// <param name="databaseType">The database type the value is written as; never empty.</param>
    void AddWithDatabaseType(DbParameterCollection parameters, string value, string databaseType);

    /// <summary>Appends a NULL parameter that names the database type of the column it is written to.</summary>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="databaseType">
    /// The database type of the column; never empty. A name ending in <c>[]</c> is an array of the type
    /// before it.
    /// </param>
    void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType);

    /// <summary>
    /// Appends one parameter holding an array of text values that names the database type of an
    /// element, for an array of a type the database does not infer from text: a native enum
    /// (ADR-0021).
    /// </summary>
    /// <remarks>
    /// The name is that of the element, as in <see cref="AddWithDatabaseType"/>; the binder says what
    /// its array type is. A NULL array is bound through <see cref="AddNullWithDatabaseType"/>, whose
    /// name is then the element's followed by <c>[]</c>. The binder owns <paramref name="values"/>
    /// afterwards: the caller does not change it. A binder for a database without array types throws
    /// <see cref="NotSupportedException"/>.
    /// </remarks>
    /// <param name="parameters">
    /// The parameters of the command receiving it, in placeholder order.
    /// </param>
    /// <param name="values">The elements, null for a NULL one; possibly none.</param>
    /// <param name="databaseType">The database type of an element; never empty.</param>
    void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    );
}
