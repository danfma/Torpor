namespace Torpor.Conversion.Arrays;

/// <summary>The name a NULL array of a named database type is bound with.</summary>
internal static class DatabaseArrayType
{
    public static string Of(string elementType) => $"{elementType}[]";
}
