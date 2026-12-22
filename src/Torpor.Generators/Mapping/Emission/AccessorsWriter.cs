using System.Collections.Generic;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>Writes the nested class of <c>[UnsafeAccessor]</c> declarations one persistence class uses.</summary>
internal static class AccessorsWriter
{
    public static void Write(
        CodeWriter code,
        IEnumerable<ConstructorAccessor> constructors,
        IEnumerable<IMemberWriter> members,
        IEnumerable<ICollectionWriter> collections,
        IEnumerable<ElementCollectionMemberWriter> elementCollections
    )
    {
        code.Open($"private static class {AccessorsClass}");

        foreach (var constructor in constructors)
        {
            code.Line(GeneratedSyntax.ConstructorAccessorAttribute);
            code.Line($"public static extern {constructor.Type} {constructor.Name}();");
        }

        foreach (var member in members)
        {
            member.WriteAccessors(code);
        }

        foreach (var collection in collections)
        {
            collection.WriteAccessors(code);
        }

        foreach (var element in elementCollections)
        {
            element.WriteAccessors(code);
        }

        code.Close();
    }
}

/// <summary>The accessor of the parameterless constructor of one class.</summary>
internal sealed record ConstructorAccessor(string Type, string Name);
