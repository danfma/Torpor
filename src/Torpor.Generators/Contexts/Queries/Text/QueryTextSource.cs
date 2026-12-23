using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Text;

/// <summary>
/// What the <c>[Query]</c> kind reads of a method: the reading of its text, null when it is no
/// query expression, where each position of it is written and, when it selects a <c>new</c>, the
/// class its rows are read into.
/// </summary>
internal sealed record QueryTextSource(QueryReading? Reading, SourceTextMap Map, DtoReading Dto)
    : QuerySource;
