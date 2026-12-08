namespace Torpor.Allocations.Tests.Reads;

/// <summary>How the children of listed or fetched owners are loaded.</summary>
internal enum ReadStrategy
{
    /// <summary>A criteria list of owners, then each owner's collection initialized on first use (batched lazy loading).</summary>
    BatchedLazy,

    /// <summary>The same criteria with <c>Fetch</c>: the children load with the owners.</summary>
    Fetch,

    /// <summary><c>Get(id, association)</c> of one owner that is not in the session.</summary>
    GetWithFetch,
}
