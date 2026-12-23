namespace Torpor.Generators.Mapping;

/// <summary>A constant of an enum column: the name a query writes and the value generated code writes.</summary>
internal sealed record EnumConstant(string Name, string Value);
