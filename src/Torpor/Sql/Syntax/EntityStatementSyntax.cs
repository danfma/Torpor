using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// Builds the statements of one entity from its <see cref="EntityShape"/>: select by key, insert,
/// update by key of the changed columns, and delete by key. It is the core's composition, not an extension point.
/// </summary>
/// <remarks>
/// <para>
/// Parameter order is part of the contract, because generated binders add parameters in that order:
/// the select binds the key columns in key order; the insert binds every column in ordinal order;
/// the update binds the changed columns in ascending ordinal order, then the key columns in key
/// order; the delete binds the key columns in key order.
/// </para>
/// <para>
/// A versioned shape (ADR-0010) adds the version to the end of each: the update sets the version
/// after the changed columns (parameter: the next value) and checks it after the key (parameter: the
/// current value); the delete checks it after the key. Select and insert are the same.
/// </para>
/// <para>
/// Every placeholder it builds is assigned to or compared with a column (<c>VALUES</c> of an
/// <c>INSERT</c>, <c>SET column =</c>, <c>WHERE column =</c>), so the database can infer the type
/// of a parameter the binder left untyped, such as an untyped NULL.
/// </para>
/// <para>
/// It checks only the rules of the shape; the node factories check the structure.
/// </para>
/// </remarks>
internal sealed class EntityStatementSyntax
{
    private readonly EntityShape _shape;
    private readonly ColumnReference[] _columns;

    public EntityStatementSyntax(EntityShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);

        _shape = shape;
        _columns = ColumnsOf(shape);
    }

    /// <summary>Builds the statement that loads one row by its key.</summary>
    /// <returns>The select of every column, in ordinal order, by the key.</returns>
    public SelectStatement SelectById() =>
        SelectStatement.From(_shape.Table, _columns, KeyCondition(firstParameter: 0));

    /// <summary>Builds the statement that loads the rows whose column equals one value, such as the children of an owner.</summary>
    /// <param name="column">The column compared with the parameter.</param>
    /// <returns>The select of every column, in ordinal order, by that column.</returns>
    public SelectStatement SelectByColumn(string column) =>
        SelectStatement.From(
            _shape.Table,
            _columns,
            Equality.Of(ColumnReference.Named(column), ParameterReference.At(0))
        );

    /// <summary>Builds the statement that inserts one row with every column.</summary>
    /// <returns>The insert of every column, in ordinal order.</returns>
    public InsertStatement Insert()
    {
        var values = new SqlExpression[_columns.Length];

        for (var i = 0; i < values.Length; i++)
        {
            values[i] = ParameterReference.At(i);
        }

        return InsertStatement.Into(_shape.Table, _columns, values);
    }

    /// <summary>Builds the statement that updates only the changed columns of one row by its key.</summary>
    /// <param name="changed">The ordinals of the columns to set.</param>
    /// <returns>The update of the changed columns, in ascending ordinal order, by the key.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="changed"/> is empty, holds an ordinal outside the shape, or holds a key ordinal.
    /// </exception>
    public UpdateStatement Update(ColumnSet changed)
    {
        if (changed.IsEmpty)
        {
            throw new ArgumentException(
                "An UPDATE needs at least one changed column.",
                nameof(changed)
            );
        }

        var assignments = new Assignment[changed.Count];
        var parameter = 0;

        foreach (var ordinal in changed)
        {
            if (ordinal >= _columns.Length)
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is out of range for table '{_shape.Table}' ({_shape.ColumnCount} columns).",
                    nameof(changed)
                );
            }

            if (ordinal == _shape.VersionOrdinal)
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is the version column of table '{_shape.Table}'; the statement sets it itself.",
                    nameof(changed)
                );
            }

            if (_shape.KeyOrdinals.Contains(ordinal))
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is a key column of table '{_shape.Table}'; a key is never updated.",
                    nameof(changed)
                );
            }

            assignments[parameter] = Assignment.Of(
                _columns[ordinal],
                ParameterReference.At(parameter)
            );

            parameter++;
        }

        if (!_shape.IsVersioned)
        {
            return UpdateStatement.Of(
                _shape.Table,
                assignments,
                RowCondition(firstParameter: parameter)
            );
        }

        var nextVersion = parameter;

        return UpdateStatement.Of(
            _shape.Table,
            WithNextVersion(assignments, nextVersion),
            RowCondition(firstParameter: nextVersion + 1)
        );
    }

    /// <summary>Builds the statement that deletes one row by its key.</summary>
    /// <returns>The delete by the key, which binds the key columns in key order.</returns>
    public DeleteStatement Delete() =>
        DeleteStatement.From(_shape.Table, RowCondition(firstParameter: 0));

    /// <summary>The assignments followed by the version set to the parameter holding its next value.</summary>
    private Assignment[] WithNextVersion(Assignment[] assignments, int parameter)
    {
        var all = new Assignment[assignments.Length + 1];

        assignments.CopyTo(all, 0);
        all[^1] = Assignment.Of(_columns[_shape.VersionOrdinal], ParameterReference.At(parameter));

        return all;
    }

    /// <summary>
    /// The condition that finds the row an update or delete writes: the key, and the current version
    /// when the shape has one, in parameter order from <paramref name="firstParameter"/>.
    /// </summary>
    private SqlExpression RowCondition(int firstParameter) =>
        Condition(firstParameter, withVersion: _shape.IsVersioned);

    /// <summary>The key columns, in key order, each equal to a parameter from <paramref name="firstParameter"/> on.</summary>
    private SqlExpression KeyCondition(int firstParameter) =>
        Condition(firstParameter, withVersion: false);

    private SqlExpression Condition(int firstParameter, bool withVersion)
    {
        var keys = _shape.KeyOrdinals;
        var count = keys.Length + (withVersion ? 1 : 0);

        if (count == 1)
        {
            return KeyEquality(keys[0], firstParameter);
        }

        var terms = new SqlExpression[count];

        for (var i = 0; i < keys.Length; i++)
        {
            terms[i] = KeyEquality(keys[i], firstParameter + i);
        }

        if (withVersion)
        {
            terms[^1] = KeyEquality(_shape.VersionOrdinal, firstParameter + keys.Length);
        }

        return Conjunction.Of(terms);
    }

    private Equality KeyEquality(int ordinal, int parameter) =>
        Equality.Of(_columns[ordinal], ParameterReference.At(parameter));

    private static ColumnReference[] ColumnsOf(EntityShape shape)
    {
        var columns = new ColumnReference[shape.ColumnCount];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = ColumnReference.Named(shape.ColumnAt(i));
        }

        return columns;
    }
}
