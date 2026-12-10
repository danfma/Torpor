namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// The naming policies of <c>Torpor.Mapping.EnumNaming</c>, by value: this netstandard2.0 generator
/// cannot reference the runtime enum, and the reader takes the number from the constant argument.
/// </summary>
internal enum NamingPolicy
{
    PascalCase = 0,
    SnakeCase = 1,
    KebabCase = 2,
    UpperSnakeCase = 3,
    AsDeclared = 4,
}
