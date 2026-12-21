using System;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Capability implemented by closed stateless write sources to execute a multi-row update as one
/// column-array command.
/// </summary>
internal interface IColumnArrayUpdateSource
{
    /// <summary>Gets how many elements the current call writes; zero when no call is running.</summary>
    int Count { get; }

    /// <summary>Gets whether writes of <paramref name="kind"/> return a database-generated version.</summary>
    /// <param name="kind">The write kind.</param>
    bool ReturnsVersion(WriteKind kind);

    /// <summary>Gets whether this source can run a multi-row update as one column-array statement on <paramref name="dataSource"/>.</summary>
    /// <param name="dataSource">The data source executing the call.</param>
    bool CanExecuteColumnArrayUpdate(DbDataSource dataSource);

    /// <summary>Disables column-array updates for this entity on <paramref name="dataSource"/>.</summary>
    /// <param name="dataSource">The data source whose driver rejected column-array binding locally.</param>
    void DisableColumnArrayUpdateFor(DbDataSource dataSource);

    /// <summary>Populates <paramref name="command"/> with the column-array update SQL and pooled column slices.</summary>
    /// <param name="command">The command to prepare.</param>
    /// <param name="arrayBinder">The column-array binder receiving each slice.</param>
    /// <param name="binder">The parameter binder for the optional scalar tenant.</param>
    /// <returns>A lease owning the rented column slices.</returns>
    ColumnSliceLease PrepareColumnArrayUpdate(
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    );

    /// <summary>Verifies and records the generated version returned for input row <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based input row index.</param>
    /// <param name="version">The database-generated version returned for that row.</param>
    void RecordColumnArrayReturnedVersion(int index, uint version);

    /// <summary>Builds the missing-version exception for a column-array update that did not return a version column.</summary>
    /// <param name="affected">The number of matched rows read before the failure.</param>
    /// <returns>The exception to throw.</returns>
    Exception MissingColumnArrayVersion(int affected);

    /// <summary>Builds and records telemetry for the stale-object exception at input row <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based input row index.</param>
    /// <returns>The exception to throw.</returns>
    Exception StaleAt(int index);
}
