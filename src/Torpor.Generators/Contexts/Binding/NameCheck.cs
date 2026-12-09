using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>Checks either aggregate name, deriving its related names from the same declaration.</summary>
internal sealed record NameCheck(
    ContextDeclaration Context,
    SelectedAggregate Aggregate,
    bool IsProperty
)
{
    private static readonly Func<NameCheck, string?>[] Rules =
    [
        static check =>
            SyntaxFacts.IsValidIdentifier(check.Name) ? null : "it is not a C# identifier",
        static check => check.Name == check.Context.Name ? "it is the name of the context" : null,
        static check =>
            ContextNames.ContextMembers.Contains(check.Name)
                ? $"a session context already has a member named '{check.Name}'"
                : null,
        static check =>
            check.Name == check.OtherName && (check.Chosen is not null || !check.OtherIsChosen)
                ? $"it is also the name of the {check.OtherMember} of this aggregate"
                : null,
        static check =>
            !check.IsProperty
            && (
                check.Name == RepositorySurface.SessionFieldOf(check.Aggregate.Part)
                || check.Name == check.Declaration.FieldName
            )
                ? $"the generator already writes a field named '{check.Name}'"
                : null,
        static check =>
            !check.IsProperty
            && check.Aggregate.Entity is { } entity
            && RepositoryForwarders
                .Of(entity, check.Aggregate.Ownership)
                .Any(forwarder => forwarder.Name == check.Name)
                ? $"the generator already writes a repository member named '{check.Name}'"
                : null,
    ];

    public string Name => Chosen ?? Default;

    private AggregateDeclaration Declaration => Aggregate.Declaration;

    private string Argument =>
        IsProperty ? ContextNames.PropertyArgument : ContextNames.RepositoryArgument;

    private string Member => IsProperty ? "repository property" : "repository class";

    private string OtherMember => IsProperty ? "repository class" : "repository property";

    private string? Chosen => IsProperty ? Declaration.Property : Declaration.Repository;

    private string Default =>
        IsProperty ? Declaration.DefaultPropertyName : Declaration.DefaultRepositoryName;

    private string OtherName => IsProperty ? Declaration.RepositoryName : Declaration.PropertyName;

    private bool OtherIsChosen =>
        IsProperty ? Declaration.Repository is not null : Declaration.Property is not null;

    public PipelineDiagnostic? Refusal() =>
        Rules
            .Select(rule => rule(this))
            .OfType<string>()
            .Select(problem =>
                PipelineDiagnostic.Of(
                    ContextDiagnostics.UnusableAggregateName,
                    Declaration.Attribute,
                    Chosen is null ? $"The default name '{Default}'" : $"{Argument} = \"{Chosen}\"",
                    Member,
                    Declaration.EntityDisplay,
                    Context.Name,
                    problem,
                    Chosen is null
                        ? $"set {Argument} = \"…\" on its [Aggregate]"
                        : $"remove it to get '{Default}', or choose another name"
                )
            )
            .FirstOrDefault();
}
