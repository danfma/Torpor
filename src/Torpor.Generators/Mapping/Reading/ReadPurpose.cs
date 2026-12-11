namespace Torpor.Generators.Mapping.Reading;

/// <summary>Why <see cref="MappingReader"/> reads a mapping, which decides what it checks and records.</summary>
internal enum ReadPurpose
{
    /// <summary>
    /// The generator's read: every diagnostic, including the generated types that already exist
    /// (TORP0012), and no symbol kept beyond the read.
    /// </summary>
    Generation,

    /// <summary>
    /// The read of the field-use suppressor (<c>MappedFieldSuppressor</c>), after the generators have
    /// run: the same checks, except that the generator's own output, which exists then, is no type
    /// conflict (TORP0012); the reader also records the domain fields the mapping's accessors use.
    /// </summary>
    FieldUse,
}
