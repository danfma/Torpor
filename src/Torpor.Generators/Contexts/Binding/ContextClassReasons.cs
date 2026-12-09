namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// The sentence TORP0072 gives for the rule a class breaks: the reader finds the fact, and the
/// words are written here. Every kind has an arm of its own; a kind this does not know gets a
/// sentence that says so, never another kind's, and never an exception: a generator that throws
/// removes every generated file.
/// </summary>
internal static class ContextClassReasons
{
    public static string Of(ContextClassProblem problem) =>
        problem.Kind switch
        {
            ContextClassProblemKind.NotPartial => "it is not partial",
            ContextClassProblemKind.FileLocal => "it is a file-local type",
            ContextClassProblemKind.Static => "it is static",
            ContextClassProblemKind.Generic => "it is generic",
            ContextClassProblemKind.NestedInATypeThatIsNotPartial =>
                "it is nested in a type that is not partial",
            ContextClassProblemKind.NestedInAFileLocalType => "it is nested in a file-local type",
            ContextClassProblemKind.AnotherBaseClass =>
                $"it has the base class '{problem.BaseClass}'",
            ContextClassProblemKind.PrimaryConstructor => "it declares a primary constructor",
            ContextClassProblemKind.ConstructorTakingTheSession =>
                "it declares a constructor taking ISession",
            ContextClassProblemKind.Record => "it is a record",
            _ => "a rule of a session context is broken",
        };
}
