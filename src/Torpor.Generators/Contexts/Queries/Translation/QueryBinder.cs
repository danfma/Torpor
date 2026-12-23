using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Binds a query model against the mapping and the method that declares it (ADR-0023, Decision 8;
/// ADR-0038, Decision 3). It knows nothing of how the model was written: a front end gives it the
/// reading and the map that places each position.
/// </summary>
internal sealed class QueryBinder(
    ContextSelection selection,
    ContextEntity entity,
    IReadOnlyList<Forwarder> forwarders
)
{
    private readonly DeclarationRules _declaration = new(forwarders);

    public BoundQuery Bind(QueryMethod method, QueryReading reading, SourceTextMap map)
    {
        var binding = new QueryBinding(map);
        binding.Refuse(_declaration.RefusalOf(method));

        var controls = FetchRules
            .RefusalsOf(method, entity)
            .Concat(PageRules.RefusalsOf(method, entity));

        foreach (var refusal in controls)
        {
            binding.Refuse(refusal);
        }

        if (reading is not ReadQuery { Model: var model })
        {
            binding.Refuse(EntityResultRules.RefusalOf(method, selection, entity));

            if (reading is RefusedQuery refused)
            {
                binding.Refuse(refused.Finding);
            }

            return BoundQuery.Refused(method, binding.Refusals);
        }

        var plan = Plan(method, model, binding);

        return plan is null || binding.IsStopped || binding.Refusals.Count > 0
            ? Refused(method, binding)
            : BoundQuery.Planned(method, plan, binding.Warnings);
    }

    /// <summary>A query with no finding of its own has to say why it has none.</summary>
    private static BoundQuery Refused(QueryMethod method, QueryBinding binding) =>
        binding.Refusals.Count == 0 && binding.IsStoppedByARefusedDeclaration
            ? BoundQuery.RefusedByTheContext(method)
            : BoundQuery.Refused(method, binding.Refusals);

    private CriteriaQuery? Plan(QueryMethod method, QueryModel model, QueryBinding binding)
    {
        if (RefuseForeignRoot(method, model, binding))
        {
            return null;
        }

        binding.Refuse(EntityResultRules.RefusalOf(method, selection, entity));

        var variable = model.Variable.Text;

        if (method.Parameters.Any(parameter => parameter.Name.TrimStart('@') == variable))
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.UnsupportedInQuery,
                    model.Variable.Range,
                    $"a range variable named like the parameter '{variable}'",
                    "; C# refuses it too: rename one of them"
                )
            );

            return null;
        }

        var members = new MemberResolver(entity, variable, binding);
        var filters = Filters(method, model, members, binding);
        var orderings = Orderings(model, members, binding);

        if (!binding.IsStopped)
        {
            RefuseUnusedParameters(method, binding);
        }

        return new CriteriaQuery(
            method.Return.Shape,
            new CriteriaClauses(
                filters,
                orderings,
                FetchRules.Of(method),
                binding.Contained,
                PageRules.Of(method)
            )
        );
    }

    private List<string> Filters(
        QueryMethod method,
        QueryModel model,
        MemberResolver members,
        QueryBinding binding
    )
    {
        var variable = model.Variable.Text;
        var constants = new ConstantResolver(binding);
        var values = new ValueResolver(method, entity, members, constants, variable, binding);

        var functions = new FunctionBinder(
            entity,
            selection.Declaration.Functions.ToList(),
            selection.Declaration.RefusedFunctions.ToList(),
            members,
            values,
            constants,
            binding
        );

        var filters = new List<string>();

        foreach (var filter in model.Filters.TakeWhile(_ => !binding.IsStopped))
        {
            var condition = new ConditionBinder(
                entity,
                members,
                values,
                constants,
                functions,
                binding
            );

            if (condition.Bind(filter) is { } bound)
            {
                filters.Add(bound);
            }
        }

        return filters;
    }

    private List<string> Orderings(QueryModel model, MemberResolver members, QueryBinding binding)
    {
        var calls = new CriteriaCalls(entity);
        var orderings = new List<string>();

        foreach (var ordering in model.Orderings.TakeWhile(_ => !binding.IsStopped))
        {
            if (members.Resolve(ordering.Member) is { } column)
            {
                orderings.Add(calls.Ordering(column, ordering.Descending));
            }
        }

        return orderings;
    }

    private static void RefuseUnusedParameters(QueryMethod method, QueryBinding binding)
    {
        var unused = method.Parameters.Where(parameter =>
            !parameter.IsControl && !binding.IsUsed(parameter)
        );

        foreach (var parameter in unused)
        {
            binding.Refuse(
                PipelineDiagnostic.Of(
                    ContextDiagnostics.ParameterNotUsed,
                    parameter.Span,
                    parameter.Name,
                    method.Name
                )
            );
        }
    }

    /// <summary>
    /// TORP0090 for a source that is no repository of the context, and TORP0079 for one that is
    /// another repository's: a repository reads its own root. Whether it refused.
    /// </summary>
    private bool RefuseForeignRoot(QueryMethod method, QueryModel model, QueryBinding binding)
    {
        var aggregates = selection.Declaration.Aggregates;
        var own = selection.DeclarationOf(entity);
        var source = model.Source.Text;

        if (source == own.PropertyName)
        {
            return false;
        }

        var read = aggregates.FirstOrDefault(aggregate => aggregate.PropertyName == source);

        if (read is null)
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.UnknownQuerySource,
                    model.Source.Range,
                    source,
                    selection.Declaration.Name,
                    string.Join(", ", aggregates.Select(aggregate => aggregate.PropertyName)),
                    model.Variable.Text,
                    own.PropertyName
                )
            );
        }
        else if (method.Return.IsRows && method.Return.RowIdentity == entity.Identity)
        {
            binding.Refuse(
                EntityResultRules.ReturnsOtherRows(method, entity.Name, read.EntityName)
            );
        }
        else
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.ResultOfAnotherEntity,
                    model.Source.Range,
                    $"'{method.Name}' reads '{source}', but a query of '{own.RepositoryName}' reads its own root; write 'from {model.Variable.Text} in {own.PropertyName}', or declare it in '{read.RepositoryName}'"
                )
            );
        }

        return true;
    }
}
