namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>What a <c>{...}</c> of a <c>[Sql]</c> query says it is, read from its text alone (ADR-0023, Decision 6).</summary>
internal abstract record PlaceholderForm;

/// <summary><c>{Order}</c>, or <c>{Order o}</c> when it registers an alias: the table of a mapped entity, by its simple or qualified name.</summary>
internal sealed record TableForm(string Entity, string? Alias) : PlaceholderForm;

/// <summary><c>{o.*}</c> or <c>{Order.*}</c>: every mapped column of an entity.</summary>
internal sealed record ColumnsForm(string Qualifier) : PlaceholderForm;

/// <summary><c>{o.Status}</c>, <c>{Order.Status}</c>, <c>{o.Total.Amount}</c> (a column, qualified by a registered alias or not qualified at all) or <c>{Billing.Order}</c> (a namespace-qualified entity): which one is known only when the names are.</summary>
internal sealed record DottedForm(string Text) : PlaceholderForm;

/// <summary>Text that is none of the forms.</summary>
internal sealed record MalformedForm(string Reason) : PlaceholderForm;
