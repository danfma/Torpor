using System;
using Torpor.Sessions.Queries;

namespace Layered.App;

internal static class Program
{
    private static int Main()
    {
        // Not replaced at build time, this call throws NotSupportedException.
        var transformer = Transformers.AliasToBean<Summary>();

        Console.WriteLine($"intercepted {transformer.GetType().GenericTypeArguments[0].Name}");

        Console.WriteLine(
            $"intercepted {Layered.Infrastructure.NoteQueries.Digests().GetType().GenericTypeArguments[0].Name}"
        );

        return 0;
    }
}
