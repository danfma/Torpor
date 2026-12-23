using System.Text;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>The written name of a type.</summary>
internal static class TypeNameText
{
    /// <summary>
    /// The name without any list of type arguments, keeping every name of the path:
    /// <c>Outer&lt;int&gt;.Inner</c> is <c>Outer.Inner</c>.
    /// </summary>
    public static string WithoutTypeArguments(string type)
    {
        var name = new StringBuilder(type.Length);
        var depth = 0;

        foreach (var character in type)
        {
            if (character == '<')
            {
                depth++;
            }
            else if (character == '>')
            {
                depth--;
            }
            else if (depth == 0)
            {
                name.Append(character);
            }
        }

        return name.ToString();
    }
}
