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

    public IReadOnlyList<PipelineDiagnostic> Refusals => _refusals;

    public IReadOnlyList<PipelineDiagnostic> Warnings => _warnings;

    public bool IsStopped { get; private set; }

    public bool IsUsed(QueryParameter parameter) => _used.Contains(parameter.Name);

    public void Use(QueryParameter parameter) => _used.Add(parameter.Name);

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

    public void Stop() => IsStopped = true;

    public void Warn(QueryFinding finding) => _warnings.Add(finding.At(map));
}
