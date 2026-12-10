using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>The generated members that can coexist with a user's own and inherited members.</summary>
internal sealed record RepositorySurface
{
    public RepositorySurface(RepositoryPart? part, IReadOnlyList<Forwarder> offered)
    {
        Part = part;
        Offered = EquatableArray.From(offered);
        SessionField = SessionFieldOf(part);
        HasSessionProperty = !(part?.Members.Any(member => IsSessionName(member.Name)) ?? false);

        Forwarders = EquatableArray.From(
            offered.Where(forwarder => !(part?.Members.Any(forwarder.IsReservedBy) ?? false))
        );
    }

    public RepositoryPart? Part { get; }

    public EquatableArray<Forwarder> Offered { get; }

    public string? DeclaredAccessibility => Part?.Accessibility;

    public string SessionField { get; }

    public bool HasSessionProperty { get; }

    public EquatableArray<Forwarder> Forwarders { get; }

    public static bool IsSessionName(string name) => name == ContextNames.SessionProperty;

    private static string SessionFieldOf(RepositoryPart? part) =>
        Enumerable
            .Range(1, int.MaxValue)
            .Select(attempt => attempt == 1 ? "_session" : $"_session{attempt}")
            .First(name => !(part?.Members.Any(member => member.Name == name) ?? false));
}
