using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// One of the two names an aggregate gives its members, the property or the repository class,
/// against what a context can declare (TORP0096). <see cref="Chosen"/> is what the attribute's
/// <see cref="Argument"/> says, or <see langword="null"/> when the name is the default one;
/// <see cref="Member"/> and <see cref="OtherMember"/> are how messages call this member and the
/// aggregate's other one. A keyword is not a problem: generated code writes it escaped.
/// </summary>
internal sealed record NameCheck(
    ContextDeclaration Context,
    AggregateDeclaration Aggregate,
    string Argument,
    string Member,
    string OtherMember,
    string? Chosen,
    string Default,
    string OtherName,
    bool OtherIsChosen
)
{
    /// <summary>What a name must not be, in order; the first rule broken speaks.</summary>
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
            check.Name == check.OtherName && check.IsTheOneToChange
                ? $"it is also the name of the {check.OtherMember} of this aggregate"
                : null,
    ];

    /// <summary>The name the member gets: the chosen one, or the default.</summary>
    public string Name => Chosen ?? Default;

    /// <summary>
    /// When both names of an aggregate are the same, the chosen one is the one to change; with
    /// both chosen, or both default, the first checked is.
    /// </summary>
    private bool IsTheOneToChange => Chosen is not null || !OtherIsChosen;

    /// <summary>TORP0096 on the aggregate's attribute, or <see langword="null"/> when the name can be used.</summary>
    public ContextDiagnostic? Refusal() =>
        Rules
            .Select(rule => rule(this))
            .OfType<string>()
            .Select(problem =>
                ContextDiagnostic.Of(
                    ContextDiagnostics.UnusableAggregateName,
                    Aggregate.Attribute,
                    Chosen is null ? $"The default name '{Default}'" : $"{Argument} = \"{Chosen}\"",
                    Member,
                    Aggregate.EntityDisplay,
                    Context.Name,
                    problem,
                    Chosen is null
                        ? $"set {Argument} = \"…\" on its [Aggregate]"
                        : $"remove it to get '{Default}', or choose another name"
                )
            )
            .FirstOrDefault();

    public static NameCheck OfProperty(
        ContextDeclaration context,
        AggregateDeclaration aggregate
    ) =>
        new(
            context,
            aggregate,
            ContextNames.PropertyArgument,
            "repository property",
            "repository class",
            aggregate.Property,
            aggregate.DefaultPropertyName,
            aggregate.RepositoryName,
            aggregate.Repository is not null
        );

    public static NameCheck OfRepository(
        ContextDeclaration context,
        AggregateDeclaration aggregate
    ) =>
        new(
            context,
            aggregate,
            ContextNames.RepositoryArgument,
            "repository class",
            "repository property",
            aggregate.Repository,
            aggregate.DefaultRepositoryName,
            aggregate.PropertyName,
            aggregate.Property is not null
        );
}
