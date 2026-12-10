namespace Torpor.Generators.Contexts;

/// <summary>
/// What a collection owns of its children, each state holding the one before it: nothing, their
/// rows (it saves them, deletes them with their owner and deletes the ones removed from it), or
/// their rows and their key column (<c>.Key(...)</c>, ADR-0019). A collection cannot own the key
/// without the rows, so that is not a state.
/// </summary>
internal enum ChildOwnership
{
    None,
    Rows,
    RowsAndKey,
}
