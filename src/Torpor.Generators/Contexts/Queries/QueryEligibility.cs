using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries;

/// <summary>A query accepted by its kind, or an attribute that leaves it to another generator.</summary>
internal sealed record QueryEligibility
{
    private QueryEligibility(string? kind, PipelineDiagnostic? diagnostic)
    {
        Kind = kind;
        Diagnostic = diagnostic;
    }

    public string? Kind { get; }

    public PipelineDiagnostic? Diagnostic { get; }

    public static QueryEligibility Ignored { get; } = new(null, null);

    public static QueryEligibility Accepted(string kind) =>
        new(
            string.IsNullOrEmpty(kind)
                ? throw new System.ArgumentException("A query kind needs a key.", nameof(kind))
                : kind,
            null
        );

    public static QueryEligibility SetAside(PipelineDiagnostic diagnostic) =>
        new(null, diagnostic ?? throw new System.ArgumentNullException(nameof(diagnostic)));
}
