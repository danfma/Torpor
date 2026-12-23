namespace Torpor.Sql.Syntax;

/// <summary>A condition that narrows the rows of a select to those of one kind.</summary>
internal interface IRowRestriction
{
    /// <summary>Gets how many parameters the condition takes.</summary>
    int ParameterCount { get; }

    /// <summary>Builds the condition on <paramref name="column"/>.</summary>
    /// <param name="column">The column that tells the kinds apart.</param>
    /// <param name="firstParameter">The index of the condition's first parameter.</param>
    /// <returns>The condition.</returns>
    SqlExpression Predicate(ColumnReference column, int firstParameter);
}
