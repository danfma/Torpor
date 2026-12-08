using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Reading;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Emission;

/// <summary>
/// Emits the repository of one aggregate, nested in its context: the typed forwarders to the
/// session (ADR-0023, Decision 3) and the queries its partial methods declare. The identifier type
/// is the mapping's, so a call with another type does not compile.
/// </summary>
internal static class RepositoryEmitter
{
    private const string ValueTask = "global::System.Threading.Tasks.ValueTask";

    private const string Token =
        "global::System.Threading.CancellationToken cancellationToken = default";

    public static void Write(
        CodeWriter code,
        ContextDeclaration context,
        BoundRepository repository
    )
    {
        var entity = repository.Entity.Type;
        var id = repository.Entity.IdType;
        var keys = $"<{entity}, {id}>";
        var fetch = $"global::Torpor.Sessions.Associations.Association<{entity}> fetch";

        // A part declared by the user decides the accessibility, and documents the class.
        if (repository.DeclaredAccessibility is null)
        {
            code.Line(
                $"/// <summary>The typed repository of {repository.Entity.Name}, over the session of its context.</summary>"
            );

            code.Open($"{repository.Accessibility} sealed partial class {repository.ClassName}");
        }
        else
        {
            code.Open($"sealed partial class {repository.ClassName}");
        }

        code.Line(GeneratedSyntax.Attribute);

        code.Line(
            $"internal {repository.ClassName}({ContextNames.Session} session) => Session = session;"
        );

        Member(
            code,
            "Gets the session of the context: the way to the rest of the session API.",
            $"public {ContextNames.Session} Session {{ get; }}"
        );

        Member(
            code,
            "Gets an entity by its identifier, as ISession.Get does.",
            $"public {entity}? Get({id} id) =>",
            $"Session.Get{keys}(id);"
        );

        Member(
            code,
            "Gets an entity by its identifier asynchronously, as ISession.GetAsync does.",
            $"public {ValueTask}<{entity}?> GetAsync({id} id, {Token}) =>",
            $"Session.GetAsync{keys}(id, cancellationToken);"
        );

        Member(
            code,
            "Gets an entity by its identifier with one association loaded, as ISession.Get does.",
            $"public {entity}? Get({id} id, {fetch}) =>",
            $"Session.Get{keys}(id, fetch);"
        );

        Member(
            code,
            "Gets an entity by its identifier with one association loaded, asynchronously, as ISession.GetAsync does.",
            $"public {ValueTask}<{entity}?> GetAsync({id} id, {fetch}, {Token}) =>",
            $"Session.GetAsync{keys}(id, fetch, cancellationToken);"
        );

        Member(
            code,
            "Tracks a new entity so the next flush inserts it, as ISession.Add does.",
            $"public void Add({entity} entity) => Session.Add<{entity}>(entity);"
        );

        Member(
            code,
            "Marks an entity for deletion, as ISession.Delete does.",
            $"public void Delete({entity} entity) => Session.Delete<{entity}>(entity);"
        );

        Member(
            code,
            "Creates a typed criteria query of the entity, as ISession.Query does.",
            $"public global::Torpor.Sessions.Queries.Criteria.ICriteria<{entity}> Query() =>",
            $"Session.Query<{entity}>();"
        );

        foreach (var query in repository.Queries)
        {
            code.Line();
            code.Line(GeneratedSyntax.Attribute);
            QueryEmitter.Write(code, context, repository, query);
        }

        code.Close();
    }

    /// <summary>A documented generated member: its summary, the attribute, its header and, when it has one, its body on the next line.</summary>
    private static void Member(CodeWriter code, string summary, string header, string? body = null)
    {
        code.Line();
        code.Line($"/// <summary>{summary}</summary>");
        code.Line(GeneratedSyntax.Attribute);
        code.Line(header);

        if (body is not null)
        {
            code.Line("    " + body);
        }
    }
}
