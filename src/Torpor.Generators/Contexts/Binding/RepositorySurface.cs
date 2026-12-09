using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>The generated members that can coexist with a user's own and inherited members.</summary>
internal sealed record RepositorySurface(RepositoryPart? Part, EquatableArray<Forwarder> Offered)
{
    public string? DeclaredAccessibility => Part?.Accessibility;

    public string SessionField => SessionFieldOf(Part);

    public bool HasSessionProperty =>
        !(Part?.Members.Any(member => IsSessionName(member.Name)) ?? false);

    public EquatableArray<Forwarder> Forwarders =>
        EquatableArray.From(
            Offered.Where(forwarder =>
                !(Part?.Members.Any(member => member.ConflictsWith(forwarder)) ?? false)
            )
        );

    public static bool IsSessionName(string name) => name == ContextNames.SessionProperty;

    public static string SessionFieldOf(RepositoryPart? part) =>
        Enumerable
            .Range(1, int.MaxValue)
            .Select(attempt => attempt == 1 ? "_session" : $"_session{attempt}")
            .First(name => !(part?.Members.Any(member => member.Name == name) ?? false));
}
