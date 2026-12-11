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
    private readonly CompositeKeyBatch? _composite;

    private KeyBatch? _batch;
    private int _valuesOfKey;

    /// <summary>Creates a collector of keys with <paramref name="width"/> columns.</summary>
    /// <param name="binder">The binder of the driver that binds the arrays.</param>
    /// <param name="width">The number of values each key binds: one for an ordinary key, one per leaf for a composite one (ADR-0026).</param>
    public KeyCollector(IParameterBinder binder, int width = 1)
    {
        ArgumentNullException.ThrowIfNull(binder);
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);

        _binder = binder;

        if (width > 1)
        {
            _composite = new CompositeKeyBatch(width);
            _batch = _composite;
        }
    }

    /// <summary>Gets the empty collection a <see cref="ParameterSink"/> over this collector holds.</summary>
    public static DbParameterCollection NoParameters { get; } = new EmptyParameters();

    /// <inheritdoc />
    public PlaceholderStyle Placeholders => _binder.Placeholders;

    /// <summary>Gets the number of keys collected.</summary>
    public int Count => _batch?.Count ?? 0;

    /// <summary>Gets the collected keys, whatever their provider type.</summary>
    /// <exception cref="InvalidOperationException">No key was collected.</exception>
    public KeyBatch Keys => _batch ?? throw new InvalidOperationException("No key was collected.");

    /// <summary>Gets the sink one key is bound into.</summary>
    public ParameterSink Sink() => new(NoParameters, this);

    /// <summary>Closes one key: it bound exactly one value.</summary>
    /// <exception cref="InvalidOperationException">The key bound no value or more than one.</exception>
    public void EndKey()
    {
        if (_composite is { } composite)
        {
            composite.EndKey();

            return;
        }

        var values = _valuesOfKey;

        _valuesOfKey = 0;

        if (values != 1)
        {
            throw SingleColumn();
        }
    }

    /// <summary>Gets the typed collection of the keys.</summary>
    /// <typeparam name="T">The provider type the keys bound.</typeparam>
    /// <exception cref="InvalidOperationException">No key was collected, or they bound another type.</exception>
    public KeyBatch<T> Batch<T>()
        where T : notnull =>
        _batch as KeyBatch<T>
        ?? throw new InvalidOperationException(
            $"The collected keys are not of provider type '{typeof(T).Name}'."
        );

    /// <summary>Appends the keys as one array parameter through the real binder.</summary>
    /// <param name="parameters">The parameters of the command receiving the array.</param>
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
        if (_composite is { } composite)
        {
            composite.Add(value);

            return;
        }

        _valuesOfKey++;

        _batch ??= new KeyBatch<T>();

        (
            _batch as KeyBatch<T>
            ?? throw new InvalidOperationException("The keys bind more than one provider type.")
        ).Add(value);
    }

    /// <inheritdoc />
    public void AddNull<T>(DbParameterCollection parameters)
        where T : notnull =>
        throw (
            _composite is null
                ? SingleColumn()
                : new InvalidOperationException(
                    "A key of a batch load needs a value in every column."
                )
        );

    /// <inheritdoc />
    public void AddArray<T>(DbParameterCollection parameters, T[] values)
        where T : notnull =>
        throw new InvalidOperationException("A key collector does not bind arrays.");

    /// <inheritdoc />
    public void AddWithDatabaseType(
        DbParameterCollection parameters,
        string value,
        string databaseType
    ) => throw DatabaseTyped();

    /// <inheritdoc />
    public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType) =>
        throw DatabaseTyped();

    private static InvalidOperationException DatabaseTyped() =>
        new(
            "A database-typed value, such as an enum, is never a key: keys are single-column provider values."
        );

    private static InvalidOperationException SingleColumn() =>
        new("Batch and fetch loading need a single-column key with a value.");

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
