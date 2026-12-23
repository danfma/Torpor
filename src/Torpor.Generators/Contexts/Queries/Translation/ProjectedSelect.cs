using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>A bound <c>select</c>, as the criteria calls that take it (ADR-0041, Decision 1).</summary>
internal abstract record ProjectedSelect
{
    private const string Criteria = "global::Torpor.Sessions.Queries.Criteria.";

    protected const string Projections = Criteria + "Projections";

    /// <summary>The class whose rows the select is read into, when there is one.</summary>
    public virtual ProjectedType? Projected => null;

    /// <summary>
    /// Whether exactly one value is read from the list of rows: a value type that is not nullable
    /// has nothing to stand for no row, and <c>UniqueResult</c> would not name the method.
    /// </summary>
    public virtual bool ReadsOneFromAList => false;

    /// <summary>The calls that follow the filters and orderings.</summary>
    /// <param name="entity">The entity the query reads.</param>
    public abstract string Calls(ContextEntity entity);

    protected static string Property(ContextEntity entity, ContextColumn column) =>
        $"{Projections}.Property({new CriteriaCalls(entity).Column(column)})";

    /// <summary>One column; <c>OrNull</c> where the method may give a <see langword="null"/>.</summary>
    /// <param name="Column">The column read.</param>
    /// <param name="OrNull">Whether the return type takes a <see langword="null"/>.</param>
    /// <param name="IsValueType">Whether the value is a value type.</param>
    /// <param name="IsRequired">Whether the method returns exactly one value.</param>
    internal sealed record Value(
        ContextColumn Column,
        bool OrNull,
        bool IsValueType,
        bool IsRequired
    ) : ProjectedSelect
    {
        public override bool ReadsOneFromAList => IsRequired && IsValueType;

        // A second row is all it takes to refuse the result, so no more are read.
        public override string Calls(ContextEntity entity) =>
            (ReadsOneFromAList ? ".Take(2)" : "") + $".SetProjection({Selected(entity)})";

        private string Selected(ContextEntity entity)
        {
            var property = Property(entity, Column);

            if (!OrNull)
            {
                return property;
            }

            var owner = IsValueType ? "NullableValueProjections" : "NullableReferenceProjections";

            return $"{Criteria}{owner}.OrNull({property})";
        }
    }

    /// <summary>The columns of a <c>new</c>, each with the member it fills.</summary>
    internal sealed record Construction(ProjectedType Type, EquatableArray<SelectedColumn> Columns)
        : ProjectedSelect
    {
        public override ProjectedType? Projected => Type;

        public override string Calls(ContextEntity entity)
        {
            var additions = string.Concat(
                Columns.Select(selected =>
                    $".Add({Property(entity, selected.Column)}, {GeneratedSyntax.Literal(selected.Member)})"
                )
            );

            var transformer =
                $"{ContextNames.ResultTransformer}<{Type.QualifiedName}>.Generated<{ProjectionNames.StructOf(Type)}>()";

            return $".SetProjection({Projections}.ProjectionList<{entity.Type}>(){additions}).SetResultTransformer({transformer})";
        }
    }
}

/// <summary>A column of a <c>new</c> and the member it fills.</summary>
internal sealed record SelectedColumn(ContextColumn Column, string Member);
