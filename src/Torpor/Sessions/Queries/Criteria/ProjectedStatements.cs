namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The statements of one projected criteria, and the refusal its select may carry.</summary>
/// <param name="Select">The select of the projected columns.</param>
/// <param name="Count">The count of its rows.</param>
/// <param name="Refusal">
/// Why the select cannot run, checked before any I/O, or <see langword="null"/>; the count runs
/// either way.
/// </param>
internal readonly record struct ProjectedStatements(
    CriteriaCommandShape Select,
    CriteriaCommandShape Count,
    string? Refusal
);
