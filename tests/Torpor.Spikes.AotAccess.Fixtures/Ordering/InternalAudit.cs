namespace Torpor.Spikes.Ordering;

/// <summary>
/// Option D probe: an internal <b>class</b> (not a struct) used as a field type, to tell whether the
/// <c>UnsafeAccessorType</c> failure is about value types or about inaccessible field types.
/// </summary>
internal sealed class InternalAudit
{
    private InternalAudit() { }
}
