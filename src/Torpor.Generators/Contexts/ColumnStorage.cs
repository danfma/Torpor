namespace Torpor.Generators.Contexts;

/// <summary>How a column holds its values.</summary>
internal enum ColumnStorage
{
    /// <summary>As the values are.</summary>
    AsIs,

    /// <summary>As the enum mapping says, with no converter of the user's: by name or by number.</summary>
    EnumMapping,

    /// <summary>Through a converter.</summary>
    Converter,
}
