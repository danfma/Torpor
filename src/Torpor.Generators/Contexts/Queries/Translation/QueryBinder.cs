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

    public BoundQuery Bind(
        QueryMethod method,
        QueryReading reading,
        SourceTextMap map,
        DtoReading dto
    )
    {
        var binding = new QueryBinding(map);
        binding.Refuse(_declaration.RefusalOf(method));

        var rows = RowsOf(reading);

        var controls = FetchRules
            .RefusalsOf(method, entity, rows)
            .Concat(PageRules.RefusalsOf(method, entity, rows));

        foreach (var refusal in controls)
        {
            binding.Refuse(refusal);
        }

        if (reading is not ReadQuery { Model: var model })
        {
            // A text that could not be read may have had a 'select', which would say what the
            // rows are, so the entity's return types are not held against it.
            if (reading is RefusedQuery refused)
            {
                binding.Refuse(refused.Finding);
            }
            else
            {
                binding.Refuse(EntityResultRules.RefusalOf(method, selection, entity));
            }

            return BoundQuery.Refused(method, binding.Refusals);
        }

        var plan = Plan(method, model, dto, binding);

        return plan is null || binding.IsStopped || binding.Refusals.Count > 0
            ? Refused(method, binding)
            : BoundQuery.Planned(method, plan, binding.Warnings);
    }

    /// <summary>Its own findings, unless the context's declaration may be what is wrong.</summary>
    private static BoundQuery Refused(QueryMethod method, QueryBinding binding) =>
        binding.MayCallARefusedDeclaration
            ? BoundQuery.RefusedByTheContext(method)
            : BoundQuery.Refused(method, binding.Refusals);

    private CriteriaQuery? Plan(
        QueryMethod method,
        QueryModel model,
        DtoReading dto,
        QueryBinding binding
    )
    {
        if (RefuseForeignRoot(method, model, binding))
        {
            return null;
        }

        // A 'select' says what the rows are, so the entity's return types do not apply to it.
        if (model.Selection is null)
        {
            binding.Refuse(EntityResultRules.RefusalOf(method, selection, entity));
        }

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

        var selected =
            model.Selection is { } selects && !binding.IsStopped
                ? new SelectionBinder(method, members, dto, binding, selection.MappedRows).Bind(
                    selects
                )
                : null;

        if (!binding.IsStopped)
        {
            RefuseUnusedParameters(method, binding);
        }

        var clauses = new CriteriaClauses(
            filters,
            orderings,
            FetchRules.Of(method),
            binding.Contained,
            PageRules.Of(method)
        );

        return new CriteriaQuery(
            model.Selection is null ? method.Return.Shape : method.Return.SelectedShape,
            clauses,
            selected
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
        else if (
            model.Selection is null
            && method.Return.IsRows
            && method.Return.RowIdentity == entity.Identity
        )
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

    private static RowsRead RowsOf(QueryReading reading) =>
        reading switch
        {
            ReadQuery { Model.Selection: null } => RowsRead.Entities,
            ReadQuery => RowsRead.Values,
            _ => RowsRead.Unknown,
        };
}
