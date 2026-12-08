using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// Applies the rules of a context to what was read and selected (ADR-0023, Decisions 1 to 3): the
/// class can be a context, every aggregate is mapped and produces members of its own, and every
/// nested repository with queries is the repository of an aggregate.
/// </summary>
internal sealed class ContextBinder
{
    private readonly List<ContextDiagnostic> _diagnostics;
    private readonly ContextSelection _selection;

    public ContextBinder(ContextSelection selection, List<ContextDiagnostic> diagnostics)
    {
        _selection = selection;
        _diagnostics = diagnostics;
    }

    private ContextDeclaration Declaration => _selection.Declaration;

    /// <summary>The context to emit, or <see langword="null"/> when the class cannot be one (TORP0072).</summary>
    public BoundContext? Bind()
    {
        if (Declaration.Problem is { } problem)
        {
            Report(
                ContextDiagnostics.NotAContextClass,
                Declaration.Class,
                Declaration.Name,
                problem
            );

            return null;
        }

        var accepted = new List<AggregateDeclaration>();
        var repositories = new List<BoundRepository>();

        foreach (var aggregate in _selection.Aggregates)
        {
            if (!IsAccepted(aggregate, accepted))
            {
                continue;
            }

            accepted.Add(aggregate.Declaration);

            // An aggregate whose mapping was rejected has no entity: that mapping's own diagnostic
            // already fails the build.
            if (aggregate.Entity is { } entity)
            {
                repositories.Add(BindRepository(aggregate.Declaration, entity));
            }
        }

        ReportRepositoriesWithoutAggregate();

        return new BoundContext(Declaration, repositories);
    }

    /// <summary>
    /// Whether an aggregate gets a repository: its entity is mapped (TORP0073) and neither of its
    /// member names is taken by an aggregate listed before it (TORP0074). A child of an owning
    /// collection is accepted with a warning (TORP0075).
    /// </summary>
    private bool IsAccepted(SelectedAggregate aggregate, List<AggregateDeclaration> accepted)
    {
        var declaration = aggregate.Declaration;

        if (!aggregate.IsMapped)
        {
            Report(
                ContextDiagnostics.UnmappedAggregate,
                declaration.Attribute,
                declaration.EntityDisplay,
                Declaration.Name
            );

            return false;
        }

        var clash = accepted
            .Select(other => (Other: other, Member: SharedMemberOf(other, declaration)))
            .FirstOrDefault(candidate => candidate.Member is not null);

        if (clash.Member is not null)
        {
            Report(
                ContextDiagnostics.DuplicateAggregateMember,
                declaration.Attribute,
                clash.Other.EntityDisplay,
                declaration.EntityDisplay,
                Declaration.Name,
                clash.Member
            );

            return false;
        }

        if (aggregate.Owner is not null && aggregate.Collection is not null)
        {
            Report(
                ContextDiagnostics.ChildListedAsAggregate,
                declaration.Attribute,
                declaration.EntityDisplay,
                Declaration.Name,
                aggregate.Owner,
                aggregate.Collection
            );
        }

        return true;
    }

    /// <summary>TORP0076: a nested class named as a repository, with queries, whose entity the context does not list.</summary>
    private void ReportRepositoriesWithoutAggregate()
    {
        var repositories = new HashSet<string>(
            Declaration.Aggregates.Select(aggregate => aggregate.RepositoryName)
        );

        var aggregates = string.Join(
            ", ",
            Declaration.Aggregates.Select(aggregate => aggregate.EntityDisplay)
        );

        foreach (var part in Declaration.Parts.Where(part => !repositories.Contains(part.Name)))
        {
            var entity = part.Name.Substring(
                0,
                part.Name.Length - AggregateDeclaration.RepositorySuffix.Length
            );

            Report(
                ContextDiagnostics.RepositoryWithoutAggregate,
                part.Class,
                Declaration.Name,
                entity,
                aggregates
            );
        }
    }

    private BoundRepository BindRepository(AggregateDeclaration aggregate, ContextEntity entity)
    {
        var part = Declaration.Parts.FirstOrDefault(part => part.Name == aggregate.RepositoryName);
        var queries = new SignatureQueryBinder(_selection, entity, _diagnostics);

        return new BoundRepository(
            aggregate.RepositoryName,
            aggregate.PropertyName,
            entity,
            part?.Accessibility,
            [.. (part?.Methods ?? default).Select(queries.Bind)]
        );
    }

    private void Report(
        DiagnosticDescriptor descriptor,
        SourceAnchor anchor,
        params string[] arguments
    ) =>
        _diagnostics.Add(new ContextDiagnostic(descriptor, anchor, EquatableArray.From(arguments)));

    /// <summary>The member two aggregates would both produce: the property first, then the repository class.</summary>
    private static string? SharedMemberOf(
        AggregateDeclaration first,
        AggregateDeclaration second
    ) =>
        first.PropertyName == second.PropertyName ? first.PropertyName
        : first.RepositoryName == second.RepositoryName ? first.RepositoryName
        : null;
}
