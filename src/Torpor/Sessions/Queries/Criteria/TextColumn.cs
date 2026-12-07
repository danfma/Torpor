using System;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated column whose provider type is string.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TValue">The non-null domain value.</typeparam>
public sealed class TextColumn<TEntity, TValue> : Column<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    /// <summary>Initializes generated text-provider metadata.</summary>
    public TextColumn(
        EntityShape shape,
        int ordinal,
        bool nullable,
        Action<TValue, ParameterSink> bind
    )
        : base(shape, ordinal, nullable, bind) { }

    /// <summary>Matches a raw provider pattern, not a converted domain value.</summary>
    public Criterion<TEntity> Like(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return new ValueCriterion<TEntity, string>(
            Shape,
            Ordinal,
            pattern,
            static (value, sink) => sink.Add(value),
            Sql.Syntax.Like.Of
        );
    }
}
