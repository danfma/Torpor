using System;
using System.ComponentModel;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>A generated physical column with a domain-typed parameter binder.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TValue">The non-null domain value.</typeparam>
public class Column<TEntity, TValue> : Operand<TEntity, TValue>
    where TEntity : class
    where TValue : notnull
{
    private readonly Action<TValue, ParameterSink> _bind;

    private Projection<TEntity, TValue>? _projection;

    /// <summary>Initializes generated metadata against the persistence's cached shape.</summary>
    private protected Column(
        EntityShape shape,
        int ordinal,
        string memberName,
        Action<TValue, ParameterSink> bind,
        Func<DbDataReader, int, TValue> read
    )
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentException.ThrowIfNullOrEmpty(memberName);
        ArgumentNullException.ThrowIfNull(bind);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, shape.ColumnCount);
        Shape = shape;
        Ordinal = ordinal;
        _bind = bind;
        MemberName = memberName;
        Read = read;
    }

    /// <summary>Gets the owning persistence shape.</summary>
    public EntityShape Shape { get; }

    /// <summary>Gets the physical shape ordinal.</summary>
    public int Ordinal { get; }

    /// <summary>Gets the name of the generated member that holds this column, such as <c>TotalAmount</c>.</summary>
    public string MemberName { get; }

    /// <summary>
    /// Reads the column of a row where it is not NULL, converted as entity hydration converts it;
    /// the caller decides NULL first (ADR-0041, Decision 2).
    /// </summary>
    internal Func<DbDataReader, int, TValue> Read { get; }

    /// <summary>
    /// Gets the column as a projection, made on first use and kept, since a generated query takes it
    /// on every execution. Two threads may each make one; either serves.
    /// </summary>
    internal Projection<TEntity, TValue> Projected =>
        _projection ??= new(
            Shape,
            Ordinal,
            MemberName,
            Read,
            allowsNull: false,
            isDistinct: false,
            underlying: null
        );

    /// <summary>
    /// Gets the column as a hole of a native query, quoted by the session's dialect and never
    /// qualified: <c>"status"</c> (ADR-0023, Decision 7).
    /// </summary>
    public MappedName Name => MappedName.Column(Shape, Ordinal);

    /// <summary>
    /// Creates metadata for generated mappings; not an application extension point. It is public only
    /// because generated code lives in the mapping assembly; a hand-made descriptor is unsupported.
    /// </summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    [SuppressMessage(
        "Design",
        "CA1000",
        Justification = "Generated code must name the closed descriptor without reflection."
    )]
    public static Column<TEntity, TValue> Generated(
        EntityShape shape,
        int ordinal,
        string memberName,
        Action<TValue, ParameterSink> bind,
        Func<DbDataReader, int, TValue> read
    ) => new(shape, ordinal, memberName, bind, read);

    /// <summary>Gets the column as a hole of a native query, qualified by a table alias: <c>o."status"</c>.</summary>
    /// <param name="alias">The alias, written unquoted: ASCII letters, digits and <c>_</c>, not starting with a digit.</param>
    /// <returns>The mapped name.</returns>
    /// <exception cref="ArgumentException"><paramref name="alias"/> is not a plain identifier.</exception>
    public MappedName Of(string alias) => MappedName.Column(Shape, Ordinal, alias);

    /// <summary>Compares equality.</summary>
    public Criterion<TEntity> Eq(TValue value) => Compare(value, Equality.Of);

    /// <summary>Compares inequality.</summary>
    public Criterion<TEntity> Ne(TValue value) => Compare(value, Inequality.Of);

    /// <summary>Compares less than.</summary>
    public Criterion<TEntity> Lt(TValue value) => Compare(value, LessThan.Of);

    /// <summary>Compares less than or equal.</summary>
    public Criterion<TEntity> Le(TValue value) => Compare(value, LessThanOrEqual.Of);

    /// <summary>Compares greater than.</summary>
    public Criterion<TEntity> Gt(TValue value) => Compare(value, GreaterThan.Of);

    /// <summary>Compares greater than or equal.</summary>
    public Criterion<TEntity> Ge(TValue value) => Compare(value, GreaterThanOrEqual.Of);

    /// <summary>Tests membership in a copied list; an empty list is FALSE.</summary>
    public Criterion<TEntity> In(params ReadOnlySpan<TValue> values) =>
        new InCriterion<TEntity, TValue>(this, values);

    /// <summary>Tests SQL NULL without invoking a converter.</summary>
    public Criterion<TEntity> IsNull() => new NullCriterion<TEntity>(Shape, Ordinal, false);

    /// <summary>Tests absence of SQL NULL.</summary>
    public Criterion<TEntity> IsNotNull() => new NullCriterion<TEntity>(Shape, Ordinal, true);

    /// <summary>Creates an ascending sort key.</summary>
    public Order<TEntity> Asc() => new(Shape, Ordinal, false);

    /// <summary>Creates a descending sort key.</summary>
    public Order<TEntity> Desc() => new(Shape, Ordinal, true);

    internal override void ValidateOperand(EntityShape shape) =>
        Criterion<TEntity>.ValidateShape(Shape, shape);

    internal override SqlExpression OperandSyntax(ref int parameter) =>
        ColumnReference.Named(Shape.ColumnAt(Ordinal));

    internal override void BindOperand(ParameterSink sink) { }

    internal override void BindValue(TValue value, ParameterSink sink) => _bind(value, sink);

    private Criterion<TEntity> Compare(
        TValue value,
        Func<SqlExpression, SqlExpression, SqlExpression> comparison
    )
    {
        ArgumentNullException.ThrowIfNull(value);

        return new ValueCriterion<TEntity, TValue>(
            Shape,
            Ordinal,
            ValueSnapshot.Copy(value),
            _bind,
            comparison
        );
    }
}
