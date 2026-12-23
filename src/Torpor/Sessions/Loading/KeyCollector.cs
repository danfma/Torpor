using System;
using System.Data.Common;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>
/// Collects the provider values of a list of keys so one array parameter can carry them (ADR-0017,
/// Decision 7). It is the binder generated code writes a key into, through <see cref="Sink"/>: the
/// generated <c>BindId</c> of an entity, or the owner key of a collection, writes into it unchanged,
/// so the provider type is the one the key's converter produces, a value-object id included.
/// </summary>
/// <remarks>
/// A key writes exactly one non-null value; <see cref="EndKey"/> checks it after each key. The
/// collector never writes to <see cref="NoParameters"/>: the real binder gets the array through
/// <see cref="BindArray"/>.
/// </remarks>
internal sealed class KeyCollector : IParameterBinder
{
    private readonly IParameterBinder _binder;

    private KeyBatch? _batch;

    /// <summary>Creates a collector of keys with <paramref name="width"/> columns.</summary>
    /// <param name="binder">The binder of the driver that binds the arrays.</param>
    /// <param name="width">The number of values each key binds: one for an ordinary key, one per leaf for a composite one (ADR-0026).</param>
    /// <param name="allowDatabaseTypes">
    /// Whether a composite key leaf bound with <see cref="AddWithDatabaseType"/> (such as a native
    /// enum label) is collected as a string for a cast <c>unnest</c> select.
    /// </param>
    public KeyCollector(IParameterBinder binder, int width = 1, bool allowDatabaseTypes = false)
    {
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);

        if (width == 1 && allowDatabaseTypes)
        {
            throw new ArgumentException(
                "Database-typed values are only supported for composite keys (width >= 2).",
                nameof(allowDatabaseTypes)
            );
        }

        _binder = binder;

        // A key of one column is typed by its first value; a composite key types each leaf so.
        _batch = width == 1 ? null : new CompositeKeyBatch(width, allowDatabaseTypes);
    }

    /// <summary>Gets the empty collection a <see cref="ParameterSink"/> over this collector holds.</summary>
    public static DbParameterCollection NoParameters { get; } = new EmptyParameters();

    /// <inheritdoc />
    public PlaceholderStyle Placeholders => _binder.Placeholders;

    /// <summary>Gets the number of keys collected.</summary>
    public int Count => _batch?.Count ?? 0;

    /// <summary>Gets the collected keys, whatever their provider types.</summary>
    /// <exception cref="InvalidOperationException">No key was collected.</exception>
    public KeyBatch Keys => _batch ?? throw new InvalidOperationException("No key was collected.");

    /// <summary>Gets the sink one key is bound into.</summary>
    public ParameterSink Sink() => new(NoParameters, this);

    /// <summary>Closes one key: it bound one value per key column.</summary>
    /// <exception cref="InvalidOperationException">The key bound another number of values, or repeats a key.</exception>
    public void EndKey() => (_batch ?? throw MissingValue()).EndKey();

    /// <summary>Gets the typed collection of the keys of one column.</summary>
    /// <typeparam name="T">The provider type the keys bound.</typeparam>
    /// <exception cref="InvalidOperationException">No key was collected, or they bound another type.</exception>
    public KeyBatch<T> Batch<T>()
        where T : notnull =>
        _batch as KeyBatch<T>
        ?? throw new InvalidOperationException(
            $"The collected keys are not of provider type '{typeof(T).Name}'."
        );

    /// <summary>Appends the keys as array parameters through the real binder.</summary>
    /// <param name="parameters">The parameters of the command receiving the arrays.</param>
    public void BindArray(DbParameterCollection parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);

        (_batch ?? throw new InvalidOperationException("No key was collected.")).Bind(
            _binder,
            parameters
        );
    }

    /// <inheritdoc />
    public void Add<T>(DbParameterCollection parameters, T value)
        where T : notnull
    {
        // The typed single-column batch takes the value directly; a composite one, or the first
        // value, goes through the strategy.
        if (_batch is KeyBatch<T> typed)
        {
            typed.AddValue(value);

            return;
        }

        (_batch ??= new KeyBatch<T>()).Add(value);
    }

    /// <inheritdoc />
    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull => throw Abandon(MissingValue());

    /// <inheritdoc />
    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull =>
        throw new InvalidOperationException("A key collector does not bind arrays.");

    /// <inheritdoc />
    public void AddArrayWithDatabaseType(
        DbParameterCollection parameters,
        string?[] values,
        string databaseType
    ) => throw new InvalidOperationException("A key collector does not bind arrays.");

    /// <inheritdoc />
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    )
    {
        RequireDatabaseType(databaseType);

        if (_batch is CompositeKeyBatch { AllowDatabaseTypes: true } composite)
        {
            if (value is null)
            {
                throw Abandon(MissingValue());
            }

            composite.AddDatabaseTyped(value);

            return;
        }

        throw Abandon(DatabaseTyped());
    }

    /// <inheritdoc />
    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
    {
        RequireDatabaseType(databaseType);

        if (_batch is CompositeKeyBatch { AllowDatabaseTypes: true })
        {
            throw Abandon(MissingValue());
        }

        throw Abandon(DatabaseTyped());
    }

    private void RequireDatabaseType(string databaseType)
    {
        if (string.IsNullOrWhiteSpace(databaseType))
        {
            _batch?.Abandon();
            ArgumentException.ThrowIfNullOrWhiteSpace(databaseType);
        }
    }

    /// <summary>Drops the key being collected before its refusal is thrown, so the batch keeps whole keys only.</summary>
    private InvalidOperationException Abandon(InvalidOperationException refusal)
    {
        _batch?.Abandon();

        return refusal;
    }

    /// <summary>The refusal of a key that does not bind exactly one value in each of its columns.</summary>
    internal static InvalidOperationException MissingValue() =>
        new(
            "Batch and fetch loading need a value in every column of a key: a single-column key binds exactly one."
        );

    private static InvalidOperationException DatabaseTyped() =>
        new(
            "Database-typed values, such as native enums, are only accepted for composite-key leaves when the batch enables them."
        );

    private sealed class EmptyParameters : DbParameterCollection
    {
        public override int Count => 0;

        public override object SyncRoot => this;

        public override int Add(object value) => throw new NotSupportedException();

        public override void AddRange(Array values) => throw new NotSupportedException();

        public override void Clear() { }

        public override bool Contains(object value) => false;

        public override bool Contains(string value) => false;

        public override void CopyTo(Array array, int index) { }

        public override System.Collections.IEnumerator GetEnumerator() =>
            Array.Empty<object>().GetEnumerator();

        public override int IndexOf(object value) => -1;

        public override int IndexOf(string parameterName) => -1;

        public override void Insert(int index, object value) => throw new NotSupportedException();

        public override void Remove(object value) { }

        public override void RemoveAt(int index) { }

        public override void RemoveAt(string parameterName) { }

        protected override DbParameter GetParameter(int index) =>
            throw new ArgumentOutOfRangeException(nameof(index));

        protected override DbParameter GetParameter(string parameterName) =>
            throw new ArgumentOutOfRangeException(nameof(parameterName));

        protected override void SetParameter(int index, DbParameter value) =>
            throw new NotSupportedException();

        protected override void SetParameter(string parameterName, DbParameter value) =>
            throw new NotSupportedException();
    }
}
