using System.Collections.Generic;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// What binding one query has found so far. Identifier and parameter problems accumulate, so one
/// build shows them all; a member or a construct the query cannot have stops it (ADR-0023,
/// Decision 4), and then nothing is said of the parameters that were not reached.
/// </summary>
internal sealed class QueryBinding(SourceTextMap map)
{
    private readonly List<PipelineDiagnostic> _refusals = [];
    private readonly List<PipelineDiagnostic> _warnings = [];
    private readonly HashSet<string> _used = [];
    private readonly List<QueryParameter> _guarded = [];

    public IReadOnlyList<PipelineDiagnostic> Refusals => _refusals;

    public IReadOnlyList<PipelineDiagnostic> Warnings => _warnings;

    /// <summary>The arrays and collections the generated method refuses as absent before it builds the query.</summary>
    public IReadOnlyList<QueryParameter> Guarded => _guarded;

    public bool IsStopped { get; private set; }

    public bool IsUsed(QueryParameter parameter) => _used.Contains(parameter.Name);

    public void Use(QueryParameter parameter) => _used.Add(parameter.Name);

    /// <summary>
    /// A null array is an empty span to <c>In</c>, so <c>!Contains</c> of one reads every row; a
    /// default <c>ImmutableArray</c> is one too, and a null collection would throw without naming
    /// the parameter.
    /// </summary>
    public void Guard(QueryParameter collection)
    {
        if (!_guarded.Contains(collection))
        {
            _guarded.Add(collection);
        }
    }

    public void Refuse(PipelineDiagnostic? refusal)
    {
        // Two comparisons with one parameter give the same refusal, placed on the parameter.
        if (refusal is not null && !_refusals.Contains(refusal))
        {
            _refusals.Add(refusal);
        }
    }

    public void Refuse(QueryFinding finding) => Refuse(finding.At(map));

    public void Stop(QueryFinding finding)
    {
        IsStopped = true;
        Refuse(finding);
    }

    public void Warn(QueryFinding finding) => _warnings.Add(finding.At(map));
}
