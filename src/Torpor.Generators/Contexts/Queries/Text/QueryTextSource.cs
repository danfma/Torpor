using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// What the <c>[Query]</c> kind reads of a method: the reading of its text, null when it is no
/// query expression, and where each position of it is written.
/// </summary>
internal sealed record QueryTextSource(QueryReading? Reading, SourceTextMap Map) : QuerySource;
