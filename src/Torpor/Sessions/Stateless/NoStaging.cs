using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// An <see cref="IEntityStaging"/> that does nothing: stateless rows never stage because
/// <see cref="Queries.EntityQueryRun.Stages"/> is always <see langword="false"/> for a stateless
/// session (ADR-0033, Decision 5).
/// </summary>
internal sealed class NoStaging : IEntityStaging
{
    public static NoStaging Instance { get; } = new();

    private NoStaging() { }

    public void OpenStaging() { }

    public void DropStaged() { }

    public void PublishStaged() { }

    public void ThrowIfUnpublishable() { }

    public void PublishValidated() { }
}
