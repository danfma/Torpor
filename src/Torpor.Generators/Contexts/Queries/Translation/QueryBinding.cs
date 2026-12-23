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
    private readonly List<QueryParameter> _contained = [];

    public IReadOnlyList<PipelineDiagnostic> Refusals => _refusals;

    public IReadOnlyList<PipelineDiagnostic> Warnings => _warnings;

    /// <summary>The arrays and collections <c>Contains</c> takes, each once.</summary>
    public IReadOnlyList<QueryParameter> Contained => _contained;

    public bool IsStopped { get; private set; }

    /// <summary>
    /// Whether a call of the query may mean a refused declaration: a query that cannot be translated
    /// then reports the declaration alone.
    /// </summary>
    public bool MayCallARefusedDeclaration { get; private set; }

    public bool IsUsed(QueryParameter parameter) => _used.Contains(parameter.Name);

    public void Use(QueryParameter parameter) => _used.Add(parameter.Name);

    public void TakenByContains(QueryParameter collection)
    {
        if (!_contained.Contains(collection))
        {
            _contained.Add(collection);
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

    /// <summary>
    /// Notes a call that may mean a refused declaration and that binding goes on with, as an
    /// accepted declaration takes it too.
    /// </summary>
    public void MarkAsCallingARefusedDeclaration() => MayCallARefusedDeclaration = true;

    /// <summary>Stops with no finding: the declaration the query needs has its own.</summary>
    public void StopForARefusedDeclaration()
    {
        MarkAsCallingARefusedDeclaration();
        IsStopped = true;
    }

    public void Warn(QueryFinding finding) => _warnings.Add(finding.At(map));

    /// <summary>A warning already placed, such as one about the return type.</summary>
    public void Warn(PipelineDiagnostic warning) => _warnings.Add(warning);
}
