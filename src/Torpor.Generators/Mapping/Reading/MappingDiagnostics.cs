using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

internal static class MappingDiagnostics
{
    private const string Category = "Torpor.Mapping";

    public static readonly DiagnosticDescriptor UnsupportedStatement = new(
        "TORP0001",
        "Unsupported mapping statement",
        "Mappings are read at build time and may only call the mapping DSL: {0}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NonConstantName = new(
        "TORP0002",
        "Mapping name must be a constant",
        "'{0}' must be a non-empty string literal or constant",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedSelector = new(
        "TORP0003",
        "Unsupported property selector",
        "A property selector must be a direct member access such as 'x => x.Name'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor IncompleteMapping = new(
        "TORP0004",
        "Incomplete mapping",
        "The mapping of {0} must call {1} exactly once",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedConstructor = new(
        "TORP0005",
        "Unsupported mapping constructor",
        "A mapping must declare exactly one parameterless instance constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateColumn = new(
        "TORP0006",
        "Duplicate column",
        "Column '{0}' is mapped more than once",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor NotABaseClass = new(
        "TORP0007",
        "DeclaredOn type is not a base class",
        "'{0}' is not a base class of '{1}'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor DuplicateMember = new(
        "TORP0008",
        "Duplicate member name",
        "Member name '{0}' is mapped more than once or is reserved by the generated code",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidComponent = new(
        "TORP0009",
        "Invalid component",
        "Component '{0}' must be a struct that implements IEquatable<{0}> and maps at least one column",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor UnsupportedMappingClass = new(
        "TORP0010",
        "Unsupported mapping class",
        "A mapping must be a non-generic, non-nested class declared in a single part",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor InvalidMappingName = new(
        "TORP0011",
        "Invalid mapping name",
        "Mapping '{0}' must be named after its entity with the 'Mapping' suffix, such as 'OrderMapping'",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor GeneratedTypeConflict = new(
        "TORP0012",
        "Generated type conflicts with an existing type",
        "Namespace '{0}' already declares '{1}', which mapping '{2}' generates",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );

    public static readonly DiagnosticDescriptor RepeatedSetting = new(
        "TORP0013",
        "Repeated mapping setting",
        "'{0}' is set more than once on the same member; only one is allowed",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true
    );
}
