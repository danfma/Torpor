using System.Linq;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Emission;

/// <summary>
/// Emits the repository of one aggregate, nested in its context: its constructor, the session it
/// forwards to, its forwarders (ADR-0023, Decision 3) and the queries its partial methods declare.
/// </summary>
internal static class RepositoryEmitter
{
    public static void Write(
        CodeWriter code,
        ContextDeclaration context,
        BoundRepository repository
    )
    {
        WriteHeader(code, repository);
        WriteSession(code, repository);

        foreach (var forwarder in repository.Forwarders)
        {
            WriteForwarder(code, repository, forwarder);
        }

        foreach (var query in repository.Queries)
        {
            code.Line();
            code.Line(GeneratedSyntax.Attribute);
            QueryEmitter.Write(code, context, repository, query);
        }

        code.Close();
    }

    /// <summary>
    /// The class header. A part declared by the user decides the accessibility and documents the
    /// class, so the generated part states neither.
    /// </summary>
    private static void WriteHeader(CodeWriter code, BoundRepository repository)
    {
        if (repository.DeclaredAccessibility is not null)
        {
            code.Open($"sealed partial class {GeneratedSyntax.Identifier(repository.ClassName)}");

            return;
        }

        code.Line(
            $"/// <summary>The typed repository of {repository.Entity.Name}, over the session of its context.</summary>"
        );

        code.Open(
            $"{repository.Accessibility} sealed partial class {GeneratedSyntax.Identifier(repository.ClassName)}"
        );
    }

    /// <summary>
    /// The field that holds the session, which every generated body goes through, the constructor
    /// the context calls, and the property that gives the session, unless a user member took its name.
    /// </summary>
    private static void WriteSession(CodeWriter code, BoundRepository repository)
    {
        var field = repository.SessionField;

        code.Line(GeneratedSyntax.Attribute);
        code.Line($"private readonly {ContextNames.Session} {field};");
        code.Line();
        code.Line(GeneratedSyntax.Attribute);

        code.Line(
            $"internal {GeneratedSyntax.Identifier(repository.ClassName)}({ContextNames.Session} session) => this.{field} = session;"
        );

        if (!repository.HasSessionProperty)
        {
            return;
        }

        code.Line();

        code.Line(
            "/// <summary>Gets the session of the context: the way to the rest of the session API.</summary>"
        );

        code.Line(GeneratedSyntax.Attribute);
        code.Line($"public {ContextNames.Session} {ContextNames.SessionProperty} => this.{field};");
    }

    /// <summary>A forwarder: the session member of its name, closed over its type arguments, given its parameters in order.</summary>
    private static void WriteForwarder(
        CodeWriter code,
        BoundRepository repository,
        Forwarder forwarder
    )
    {
        var parameters = forwarder.Parameters.Select(parameter =>
            $"{parameter.Type} {parameter.Name}{(parameter.IsOptional ? " = default" : "")}"
        );

        var arguments = forwarder.Parameters.Select(parameter => parameter.Name);
        var closed = $"{forwarder.Name}<{string.Join(", ", forwarder.TypeArguments)}>";

        code.Line();
        code.Line($"/// <summary>{forwarder.Summary}</summary>");
        code.Line(GeneratedSyntax.Attribute);

        code.Line(
            $"public {forwarder.ReturnType} {forwarder.Name}({string.Join(", ", parameters)}) =>"
        );

        code.Line($"    this.{repository.SessionField}.{closed}({string.Join(", ", arguments)});");
    }
}
