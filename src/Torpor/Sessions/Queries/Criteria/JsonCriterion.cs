using System;
using Torpor.Conversion;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

internal static class JsonPathGuard
{
    public static string[] CopyPath(string[] path)
    {
        ArgumentNullException.ThrowIfNull(path);
        JsonSyntax.ValidatePath(path, nameof(path));

        return [.. path];
    }

    public static void ValidateDescriptor(EntityShape shape, int ordinal)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, shape.ColumnCount);
    }

    public static void ValidateScalarKey(string key, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(key, parameterName);
        JsonSyntax.ValidateSegment(key, parameterName);
    }

    public static string[] CopyKeys(ReadOnlySpan<string> keys, string parameterName)
    {
        var copy = keys.ToArray();

        for (var i = 0; i < copy.Length; i++)
        {
            JsonSyntax.ValidateSegment(copy[i], parameterName);
        }

        return copy;
    }

    public static SqlExpression TargetOf(EntityShape shape, int ordinal, string[]? path)
    {
        var column = ColumnReference.Named(shape.ColumnAt(ordinal));

        return path is null ? column : JsonPathExtract.Of(column, path, asText: false);
    }

    public static void ValidateEnumDefined<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
        {
            throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                $"The value is not a defined member of enum '{typeof(TEnum).Name}'."
            );
        }
    }
}

internal sealed class JsonValueCriterion<TEntity, TValue>(
    EntityShape shape,
    int ordinal,
    string[] path,
    JsonScalarType? scalarType,
    TValue value,
    Action<TValue, ParameterSink> bind,
    Func<SqlExpression, SqlExpression, SqlExpression> comparison
) : Criterion<TEntity>
    where TEntity : class
    where TValue : notnull
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) =>
        comparison(
            JsonPathExtract.Of(
                ColumnReference.Named(shape.ColumnAt(ordinal)),
                path,
                asText: true,
                scalarType
            ),
            ParameterReference.At(parameter++)
        );

    internal override void Bind(ParameterSink sink) => bind(ValueSnapshot.Copy(value), sink);
}

internal sealed class JsonNullCriterion<TEntity>(
    EntityShape shape,
    int ordinal,
    string[] path,
    bool asText,
    bool notNull
) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter)
    {
        var extract = JsonPathExtract.Of(
            ColumnReference.Named(shape.ColumnAt(ordinal)),
            path,
            asText
        );

        return notNull ? Sql.Syntax.IsNotNull.Of(extract) : Sql.Syntax.IsNull.Of(extract);
    }

    internal override void Bind(ParameterSink sink) { }
}

internal sealed class JsonInCriterion<TEntity, TValue> : Criterion<TEntity>
    where TEntity : class
    where TValue : notnull
{
    private readonly EntityShape _shape;
    private readonly int _ordinal;
    private readonly string[] _path;
    private readonly JsonScalarType? _scalarType;
    private readonly Action<TValue, ParameterSink> _bind;
    private readonly TValue[] _values;

    internal JsonInCriterion(
        EntityShape shape,
        int ordinal,
        string[] path,
        JsonScalarType? scalarType,
        Action<TValue, ParameterSink> bind,
        ReadOnlySpan<TValue> values,
        Action<TValue>? validate = null
    )
    {
        _shape = shape;
        _ordinal = ordinal;
        _path = path;
        _scalarType = scalarType;
        _bind = bind;
        _values = values.ToArray();

        for (var i = 0; i < _values.Length; i++)
        {
            ArgumentNullException.ThrowIfNull(_values[i]);
            validate?.Invoke(_values[i]);
            _values[i] = ValueSnapshot.Copy(_values[i]);
        }
    }

    internal override void Validate(EntityShape shape) => ValidateShape(_shape, shape);

    internal override SqlExpression Syntax(ref int parameter)
    {
        if (_values.Length == 0)
        {
            return FalsePredicate.Create();
        }

        var values = new SqlExpression[_values.Length];

        for (var i = 0; i < values.Length; i++)
        {
            values[i] = ParameterReference.At(parameter++);
        }

        return InPredicate.Of(
            JsonPathExtract.Of(
                ColumnReference.Named(_shape.ColumnAt(_ordinal)),
                _path,
                asText: true,
                _scalarType
            ),
            values
        );
    }

    internal override void Bind(ParameterSink sink)
    {
        foreach (var value in _values)
        {
            _bind(ValueSnapshot.Copy(value), sink);
        }
    }
}

internal sealed class JsonContainsCriterion<TEntity>(
    EntityShape shape,
    int ordinal,
    string[]? path,
    string json
) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) =>
        JsonContains.Of(
            JsonPathGuard.TargetOf(shape, ordinal, path),
            ParameterReference.At(parameter++)
        );

    internal override void Bind(ParameterSink sink) =>
        sink.AddWithDatabaseType(json, JsonbDocuments.DatabaseType);
}

internal sealed class JsonHasKeyCriterion<TEntity>(
    EntityShape shape,
    int ordinal,
    string[]? path,
    string key
) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter) =>
        JsonHasKey.Of(
            JsonPathGuard.TargetOf(shape, ordinal, path),
            ParameterReference.At(parameter++)
        );

    internal override void Bind(ParameterSink sink) => sink.Add(key);
}

internal sealed class JsonHasKeysCriterion<TEntity>(
    EntityShape shape,
    int ordinal,
    string[]? path,
    string[] keys,
    bool all
) : Criterion<TEntity>
    where TEntity : class
{
    internal override void Validate(EntityShape expected) => ValidateShape(shape, expected);

    internal override SqlExpression Syntax(ref int parameter)
    {
        var target = JsonPathGuard.TargetOf(shape, ordinal, path);
        var references = new ParameterReference[keys.Length];

        for (var i = 0; i < references.Length; i++)
        {
            references[i] = ParameterReference.At(parameter++);
        }

        return all ? JsonHasAllKeys.Of(target, references) : JsonHasAnyKey.Of(target, references);
    }

    internal override void Bind(ParameterSink sink)
    {
        foreach (var key in keys)
        {
            sink.Add(key);
        }
    }
}
