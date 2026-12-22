namespace Torpor.Generators.Contexts.Queries.Language;

/// <summary>
/// What a front end read: the model, or the finding that stopped it. Neither is set when the text is
/// no query expression at all, which the binder reports, since it knows the source to name.
/// </summary>
internal sealed record QueryReading(QueryModel? Model, QueryFinding? Refusal);
