using System.Collections.Generic;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Contexts.Emission;

/// <summary>Emits only the throwing query implementations of refused repository parts.</summary>
internal static class RefusedRepositoryEmitter
{
    public static void Write(
        CodeWriter code,
        ContextDeclaration context,
        IReadOnlyList<RefusedRepository> repositories
    )
    {
        foreach (var repository in repositories)
        {
            code.Line();
            code.Open(repository.Header);

            foreach (var method in repository.Methods)
            {
                QueryEmitter.WriteRefusal(
                    code,
                    $"{context.Name}.{repository.Name}.{method.Name}",
                    method,
                    repository.Reason
                );
            }

            code.Close();
        }
    }
}
