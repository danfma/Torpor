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

    /// <summary>The calls that follow the filters and orderings.</summary>
    /// <param name="entity">The entity the query reads.</param>
    public abstract string Calls(ContextEntity entity);

    protected static string Property(ContextEntity entity, ContextColumn column) =>
        $"{Projections}.Property({new CriteriaCalls(entity).Column(column)})";

    /// <summary>One column; <c>OrNull</c> where the method may give no value.</summary>
    internal sealed record Value(ContextColumn Column, bool OrNull, bool IsValueType)
        : ProjectedSelect
    {
        public override string Calls(ContextEntity entity) => $".SetProjection({Selected(entity)})";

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
