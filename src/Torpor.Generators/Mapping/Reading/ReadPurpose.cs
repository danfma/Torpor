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
    /// The read of <see cref="MappedFieldSuppressor"/>, after the generators have run: the generated
    /// types exist then, so they are no conflict, and the reader records the domain fields the
    /// mapping's accessors use. It reports nothing.
    /// </summary>
    FieldUse,
}
