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
    private readonly List<string> _guarded = [];

    public IReadOnlyList<PipelineDiagnostic> Refusals => _refusals;

    public IReadOnlyList<PipelineDiagnostic> Warnings => _warnings;

    /// <summary>The arrays and collections the generated method refuses as null before it builds the query.</summary>
    public IReadOnlyList<string> Guarded => _guarded;

    public bool IsStopped { get; private set; }

    public bool IsUsed(QueryParameter parameter) => _used.Contains(parameter.Name);

    public void Use(QueryParameter parameter) => _used.Add(parameter.Name);

    /// <summary>
    /// A null array is an empty span to <c>In</c>, so <c>!Contains</c> of one reads every row; a
    /// null collection would throw without naming the parameter.
    /// </summary>
    public void Guard(QueryParameter collection)
    {
        if (!_guarded.Contains(collection.Name))
        {
            _guarded.Add(collection.Name);
        }
    }

    public void Refuse(PipelineDiagnostic? refusal)
    {
        if (refusal is not null)
        {
            _refusals.Add(refusal);
        }
    }

    public void Refuse(QueryFinding finding) => _refusals.Add(finding.At(map));

    public void Stop(QueryFinding finding)
    {
        IsStopped = true;
        Refuse(finding);
    }

    public void Warn(QueryFinding finding) => _warnings.Add(finding.At(map));
}
