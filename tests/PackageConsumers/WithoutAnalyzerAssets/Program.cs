using System;
using Torpor.Sessions.Queries;

namespace WithoutAnalyzerAssets;

internal static class Program
{
    private static int Main()
    {
        // Not replaced at build time, this call throws NotSupportedException.
        var transformer = Transformers.AliasToBean<Tag>();

        Console.WriteLine($"intercepted {transformer.GetType().GenericTypeArguments[0].Name}");

        return 0;
    }
}
