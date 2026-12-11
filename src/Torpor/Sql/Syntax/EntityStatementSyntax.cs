using System;
using System.Linq;
using Torpor.Sessions.Associations;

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
/// A generated version (ADR-0016) is never written: the insert leaves it out of its columns, so the
/// parameters number the other columns from the first; the update has no next-version assignment, so
/// it binds the changed columns, the key and the current version. Both return the version.
/// </para>
/// <para>
/// A shape with an owner key column (ADR-0019) adds one parameter to the insert, after every mapped
/// column's, and one column to the array select of its collection; update and delete never name it.
/// </para>
/// <para>
/// Tenant metadata adds the ownership predicate after the key and optional current version.
/// Collection selects bind ownership after their owner key. The core must bind the canonical
/// tenant value in this trailing slot; generated entity binders do not own that parameter.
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

    /// <summary>Builds the statement that loads one row by its key and locks it (ADR-0020).</summary>
    /// <param name="rowLock">The lock taken on the row.</param>
    /// <returns><see cref="SelectById"/>, followed by the lock; it binds what <see cref="SelectById"/> binds.</returns>
    public LockingSelectStatement SelectByIdLocked(SqlRowLock rowLock) =>
        LockingSelectStatement.Of(SelectById(), rowLock);

    /// <summary>
    /// Builds the statement that locks the row of a tracked entity and verifies it is still the row
    /// the session saw (ADR-0020, Decision 3).
    /// </summary>
    /// <param name="rowLock">The lock taken on the row.</param>
    /// <returns>
    /// The select of the key columns, in key order, by the condition of a delete (the key, the
    /// current version when the shape has one, the tenant), followed by the lock; it binds what
    /// <see cref="Delete"/> binds. No row means the row is gone, changed or no longer visible.
    /// </returns>
    public LockingSelectStatement VerifyLockedRow(SqlRowLock rowLock) =>
        LockingSelectStatement.Of(
            SelectStatement.From(
                _shape.Table,
                KeyColumnReferences(),
                RowCondition(firstParameter: 0)
            ),
            rowLock
        );

    /// <summary>Builds the statement that loads the rows whose column equals one value, such as the children of an owner.</summary>
    /// <param name="column">The column compared with the parameter.</param>
    /// <returns>The select of every column, in ordinal order, by that column.</returns>
    public SelectStatement SelectByColumn(string column) => SelectByColumns(KeyColumns.Of(column));

    /// <summary>
    /// Builds the statement that loads the rows whose columns equal the parameters, one each in
    /// <paramref name="columns"/> order, such as the children of an owner with a composite key (ADR-0026).
    /// </summary>
    /// <param name="columns">The columns compared with the parameters, in key order.</param>
    /// <returns>The select of every column, in ordinal order; the tenant (if any) follows the key parameters.</returns>
    public SelectStatement SelectByColumns(KeyColumns columns) =>
        SelectStatement.From(
            _shape.Table,
            _columns,
            WithTenant(KeyEquality(columns), columns.Count)
        );

    /// <summary>Builds the statement that loads the rows whose column equals any element of one array parameter.</summary>
    /// <param name="column">The column compared with the array.</param>
    /// <returns>
    /// The select of every column, in ordinal order, and, when <paramref name="column"/> is the owner key
    /// column of the shape (ADR-0019), that column last, so the loader can stitch each row to its owner;
    /// the array is the first parameter, the tenant (if any) the second.
    /// </returns>
    public SelectStatement SelectByColumnIn(string column) =>
        SelectByColumnsIn(KeyColumns.Of(column));

    /// <summary>
    /// Builds the statement that loads the rows whose columns, taken together, equal the elements at
    /// one position of the array parameters, one array per column (ADR-0026, Decision 5).
    /// </summary>
    /// <param name="columns">The columns compared with the arrays, in key order.</param>
    /// <returns>
    /// As <see cref="SelectByColumnIn"/>, with the owner key columns (ADR-0019) last when they are
    /// among <paramref name="columns"/>; the arrays are the first parameters, one per column, the
    /// tenant (if any) follows.
    /// </returns>
    public SelectStatement SelectByColumnsIn(KeyColumns columns) =>
        SelectStatement.From(
            _shape.Table,
            SelectedColumns(columns),
            WithTenant(KeyMembership(columns), columns.Count)
        );

    /// <summary>Builds the statement that loads the rows whose key equals any of the given keys, by one array parameter per key column.</summary>
    /// <returns>The select of every column, in ordinal order; the arrays are the first parameters in key order, the tenant (if any) follows.</returns>
    public SelectStatement SelectByKeys() => SelectByColumnsIn(KeyColumnsOfShape());

    /// <summary>Builds the statement that inserts one row with every column.</summary>
    /// <returns>
    /// The insert of every column, in ordinal order; for a generated version (ADR-0016) every column
    /// but the version, which the statement returns. A shape with an owner key column (ADR-0019) adds
    /// it last, with the parameter after the last mapped column's.
    /// </returns>
    public InsertStatement Insert()
    {
        var columns = InsertColumns();
        var values = new SqlExpression[columns.Length];

        for (var i = 0; i < values.Length; i++)
        {
            values[i] = ParameterReference.At(i);
        }

        return InsertStatement.Into(_shape.Table, columns, values, VersionReturned());
    }

    /// <summary>Builds the statement that updates only the changed columns of one row by its key.</summary>
    /// <param name="changed">The ordinals of the columns to set.</param>
    /// <returns>The update of the changed columns, in ascending ordinal order, by the key.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="changed"/> is empty and the shape is unversioned, holds an ordinal outside the shape, or holds a key ordinal.
    /// </exception>
    public UpdateStatement Update(ColumnSet changed) => Update(changed, VersionWrite.Checked);

    /// <summary>Builds the statement that updates one row by its key, writing the version as <paramref name="version"/> says.</summary>
    /// <param name="changed">The ordinals of the columns to set.</param>
    /// <param name="version">
    /// <see cref="VersionWrite.Checked"/>: a versioned shape sets the next counter value and checks the
    /// current version; an empty <paramref name="changed"/> then writes the version alone (ADR-0024). A
    /// generated version has no assignable column, so the empty set writes the first key column to
    /// itself, which makes the database write a new row version. <see cref="VersionWrite.AlreadyWritten"/>:
    /// no version assignment and no version predicate; a generated version is still returned.
    /// </param>
    /// <returns>The update by the key.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="changed"/> is empty and the shape is unversioned or <paramref name="version"/> is
    /// <see cref="VersionWrite.AlreadyWritten"/>, holds an ordinal outside the shape, or holds a key ordinal.
    /// </exception>
    public UpdateStatement Update(ColumnSet changed, VersionWrite version)
    {
        var checksVersion = _shape.IsVersioned && version == VersionWrite.Checked;

        if (changed.IsEmpty && !checksVersion)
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

            if (ordinal == _shape.TenantOrdinal)
            {
                throw new ArgumentException(
                    $"Column ordinal {ordinal} is the tenant column of table '{_shape.Table}'; ownership is never updated.",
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

        var setsNextVersion = checksVersion && !_shape.IsVersionGenerated;

        return UpdateStatement.Of(
            _shape.Table,
            AssignmentsOf(assignments, setsNextVersion),
            Condition(
                firstParameter: setsNextVersion ? parameter + 1 : parameter,
                withVersion: checksVersion
            ),
            VersionReturned()
        );
    }

    /// <summary>Builds the statement that deletes one row by its key.</summary>
    /// <returns>The delete by the key, which binds the key columns in key order.</returns>
    public DeleteStatement Delete() =>
        DeleteStatement.From(_shape.Table, RowCondition(firstParameter: 0));

    /// <summary>The key columns, in key order.</summary>
    private ColumnReference[] KeyColumnReferences()
    {
        var keys = _shape.KeyOrdinals;
        var columns = new ColumnReference[keys.Length];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = _columns[keys[i]];
        }

        return columns;
    }

    /// <summary>The columns an insert names: the mapped ones but a generated version, then the owner key (ADR-0019).</summary>
    private ColumnReference[] InsertColumns()
    {
        var mapped = _shape.IsVersionGenerated ? ColumnsWithoutVersion() : _columns;

        return _shape.OwnerKeyColumns is { } ownerKey
            ? [.. mapped, .. ownerKey.Select(ColumnReference.Named)]
            : mapped;
    }

    /// <summary>Every column but the generated version, in ordinal order.</summary>
    private ColumnReference[] ColumnsWithoutVersion()
    {
        var columns = new ColumnReference[_columns.Length - 1];
        var next = 0;

        for (var ordinal = 0; ordinal < _columns.Length; ordinal++)
        {
            if (ordinal != _shape.VersionOrdinal)
            {
                columns[next++] = _columns[ordinal];
            }
        }

        return columns;
    }

    /// <summary>The columns an insert or update returns: the generated version, or none.</summary>
    private ColumnReference[] VersionReturned() =>
        _shape.IsVersionGenerated ? [_columns[_shape.VersionOrdinal]] : [];

    /// <summary>
    /// The assignments of an update: with the next counter value appended, or, when nothing else is
    /// set and the version is generated, the first key column set to itself (ADR-0024).
    /// </summary>
    private Assignment[] AssignmentsOf(Assignment[] assignments, bool setsNextVersion)
    {
        if (setsNextVersion)
        {
            return WithNextVersion(assignments, assignments.Length);
        }

        return assignments.Length == 0 ? [KeyToItself()] : assignments;
    }

    /// <summary>The first key column assigned to itself, the write that moves a version the database owns.</summary>
    private Assignment KeyToItself()
    {
        var key = _columns[_shape.KeyOrdinals[0]];

        return Assignment.Of(key, key);
    }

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
        var versionCount = withVersion ? 1 : 0;
        var count = keys.Length + versionCount + (_shape.IsTenantScoped ? 1 : 0);

        if (count == 1)
        {
            return ColumnEquality(keys[0], firstParameter);
        }

        var terms = new SqlExpression[count];

        for (var i = 0; i < keys.Length; i++)
        {
            terms[i] = ColumnEquality(keys[i], firstParameter + i);
        }

        if (withVersion)
        {
            terms[keys.Length] = ColumnEquality(
                _shape.VersionOrdinal,
                firstParameter + keys.Length
            );
        }

        if (_shape.IsTenantScoped)
        {
            terms[^1] = ColumnEquality(
                _shape.TenantOrdinal,
                firstParameter + keys.Length + versionCount
            );
        }

        return Conjunction.Of(terms);
    }

    private SqlExpression WithTenant(SqlExpression condition, int parameter) =>
        _shape.IsTenantScoped
            ? Conjunction.Of([condition, ColumnEquality(_shape.TenantOrdinal, parameter)])
            : condition;

    /// <summary>The columns the select by <paramref name="columns"/> reads: the mapped ones, and the owner key last when the select is by that key.</summary>
    private ColumnReference[] SelectedColumns(KeyColumns columns)
    {
        if (
            _shape.OwnerKeyColumns is not { } ownerKey
            || !ownerKey.All(column => columns.Contains(column))
        )
        {
            return _columns;
        }

        return [.. _columns, .. ownerKey.Select(ColumnReference.Named)];
    }

    /// <summary>The key columns of the shape, in key order, named as the statements name them.</summary>
    private KeyColumns KeyColumnsOfShape()
    {
        var keys = _shape.KeyOrdinals;
        var names = new string[keys.Length];

        for (var i = 0; i < names.Length; i++)
        {
            names[i] = _shape.ColumnAt(keys[i]);
        }

        return KeyColumns.Of(names);
    }

    /// <summary>Each column equal to the parameter at its position, from the first one.</summary>
    private static SqlExpression KeyEquality(KeyColumns columns)
    {
        var terms = new SqlExpression[columns.Count];

        for (var i = 0; i < terms.Length; i++)
        {
            terms[i] = Equality.Of(ColumnReference.Named(columns[i]), ParameterReference.At(i));
        }

        return terms.Length == 1 ? terms[0] : Conjunction.Of(terms);
    }

    /// <summary>One column in an array, or several in their arrays taken together.</summary>
    private static SqlExpression KeyMembership(KeyColumns columns)
    {
        if (columns.Count == 1)
        {
            return InArrayPredicate.Of(ColumnReference.Named(columns[0]), ParameterReference.At(0));
        }

        var operands = new SqlExpression[columns.Count];
        var values = new ParameterReference[columns.Count];

        for (var i = 0; i < operands.Length; i++)
        {
            operands[i] = ColumnReference.Named(columns[i]);
            values[i] = ParameterReference.At(i);
        }

        return InKeysPredicate.Of(operands, values);
    }

    private Equality ColumnEquality(int ordinal, int parameter) =>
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
