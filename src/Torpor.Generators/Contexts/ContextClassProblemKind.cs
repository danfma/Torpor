namespace Torpor.Generators.Contexts;

/// <summary>
/// Why a class that carries <c>[Aggregate]</c> cannot be a session context (TORP0072), in the
/// order the rules are checked: the first one broken is the one kept.
/// </summary>
internal enum ContextClassProblemKind
{
    Record,
    NotPartial,
    FileLocal,
    Static,
    Generic,
    NestedInATypeThatIsNotPartial,
    NestedInAFileLocalType,
    AnotherBaseClass,
    PrimaryConstructor,
    ConstructorTakingTheSession,
}
