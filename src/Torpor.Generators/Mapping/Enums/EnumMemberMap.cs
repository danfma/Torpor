namespace Torpor.Generators.Mapping.Enums;

/// <summary>One declared member of an enum: its name, its value and the name stored for it, if text.</summary>
internal sealed record EnumMemberMap(string Name, long Value, string? StoredName);
