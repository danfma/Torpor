using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Syntax;

/// <summary>The checks the enum nodes share on their lists.</summary>
internal static class EnumLabels
{
    public static string[] Checked(IEnumerable<string> labels, string parameter)
    {
        var copy = labels.ToArray();

        if (copy.Length == 0 || copy.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException(
                "An enum needs at least one label, and no label may be blank.",
                parameter
            );
        }

        return copy;
    }
}
