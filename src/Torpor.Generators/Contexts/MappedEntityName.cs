namespace Torpor.Generators.Contexts;

/// <summary>A mapped entity of the assembly by its simple name and its CLR identity: how a native query names it, and how messages list it.</summary>
internal sealed record MappedEntityName(string Name, string Identity);
