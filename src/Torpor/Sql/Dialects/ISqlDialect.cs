namespace Torpor.Sql.Dialects;

/// <summary>
/// Turns entity metadata into SQL text: quoting and statement shape. A dialect is pure text and
/// knows nothing about drivers. Callers cache the result; implementations need not.
/// </summary>
/// <remarks>
/// <para>
/// Parameter order is part of the contract, because generated binders add parameters in that order:
/// <c>SelectById</c> binds the key columns in key order; <c>Insert</c> binds every column in
/// ordinal order; <c>Update</c> binds the changed columns in ascending ordinal order, then the key
/// columns in key order.
/// </para>
/// <para>
/// Every placeholder a dialect renders is in an assignment or comparison context with a column
/// (<c>VALUES</c> of an <c>INSERT</c>, <c>SET column =</c>, <c>WHERE column =</c>), so the database
/// can infer the type of a parameter the binder left untyped, such as an untyped NULL.
/// </para>
/// </remarks>
public interface ISqlDialect
{
    /// <summary>Quotes an identifier, escaping any embedded quote character.</summary>
    /// <param name="identifier">The unquoted identifier.</param>
    /// <returns>The quoted identifier.</returns>
    string QuoteIdentifier(string identifier);

    /// <summary>Renders the statement that loads one row by its key.</summary>
    /// <param name="shape">The entity shape.</param>
    /// <param name="placeholders">The parameter placeholder style of the driver.</param>
    /// <returns>The SQL text.</returns>
    string SelectById(EntityShape shape, PlaceholderStyle placeholders);

    /// <summary>Renders the statement that inserts one row with every column.</summary>
    /// <param name="shape">The entity shape.</param>
    /// <param name="placeholders">The parameter placeholder style of the driver.</param>
    /// <returns>The SQL text.</returns>
    string Insert(EntityShape shape, PlaceholderStyle placeholders);

    /// <summary>Renders the statement that updates only the changed columns of one row by its key.</summary>
    /// <param name="shape">The entity shape.</param>
    /// <param name="changed">The ordinals of the columns to set; must not be empty, within the shape and never a key column.</param>
    /// <param name="placeholders">The parameter placeholder style of the driver.</param>
    /// <returns>The SQL text.</returns>
    /// <exception cref="System.ArgumentException">
    /// <paramref name="changed"/> is empty, holds an ordinal outside the shape, or holds a key ordinal.
    /// </exception>
    string Update(EntityShape shape, ColumnSet changed, PlaceholderStyle placeholders);
}
