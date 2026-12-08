using Torpor.Sessions.Queries;

namespace Layered.Infrastructure;

/// <summary>A DTO filled from a native SQL result, beside the mapping.</summary>
public sealed record NoteDigest(string Text);

public static class NoteQueries
{
    /// <summary>A call site in the mapping project.</summary>
    public static ResultTransformer<NoteDigest> Digests() => Transformers.AliasToBean<NoteDigest>();

    /// <summary>Proof that the mapping generator ran here too: its registry exists.</summary>
    public static void Register(Torpor.Sessions.MappingCatalog catalog) =>
        TorporMappings.AddTo(catalog);
}
