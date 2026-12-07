using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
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
    private TextColumn(EntityShape shape, int ordinal, Action<TValue, ParameterSink> bind)
        : base(shape, ordinal, bind) { }

    /// <summary>Creates text-provider metadata for generated mappings only.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static new TextColumn<TEntity, TValue> Generated(
        EntityShape shape,
        int ordinal,
        Action<TValue, ParameterSink> bind
    ) => new(shape, ordinal, bind);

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
