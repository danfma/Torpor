using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The mappings one <see cref="ManyToManyResolver"/> run works on: the accepted entity maps by
/// result position, what it replaces in them, what it rejects and why.
/// </summary>
internal sealed class ManyToManyResolution
{
    private readonly EquatableArray<MappingResult> _results;
    private readonly Dictionary<int, EntityMap> _maps = [];
    private readonly Dictionary<string, int> _byEntity = [];
    private readonly HashSet<string> _rejectedByReader;
    private readonly HashSet<int> _rejected = [];
    private readonly List<(int Index, int On)> _dependencies = [];
    private readonly Dictionary<int, List<PipelineDiagnostic>> _diagnostics = [];

    public ManyToManyResolution(EquatableArray<MappingResult> results, MappedEntities entities)
    {
        _results = results;
        _rejectedByReader = [.. entities.Rejected];
        Targets = [];

        foreach (var target in entities.Targets)
        {
            // An entity mapped twice is TORP0023's; the first mapping stands for it here.
            if (!Targets.ContainsKey(target.Identity))
            {
                Targets.Add(target.Identity, target);
            }
        }

        for (var index = 0; index < results.Count; index++)
        {
            if (results[index].Map is { } map)
            {
                _maps.Add(index, map);

                if (!_byEntity.ContainsKey(map.EntityIdentity))
                {
                    _byEntity.Add(map.EntityIdentity, index);
                }
            }
        }
    }

    /// <summary>Every mapped entity of the compilation, as a collection may target it.</summary>
    public Dictionary<string, ReferenceTarget> Targets { get; }

    /// <summary>The accepted maps with their result positions, as they stand now.</summary>
    public IEnumerable<(int Index, EntityMap Map)> Maps =>
        _maps.Keys.OrderBy(index => index).ToList().Select(index => (index, _maps[index]));

    /// <summary>The subclass mappings, which have no entity map but may own element collections.</summary>
    public IEnumerable<SubclassMap> Subclasses =>
        _results.Select(result => result.Subclass).OfType<SubclassMap>();

    public bool TryFind(string entity, out int index, out EntityMap? map)
    {
        map = null;

        if (!_byEntity.TryGetValue(entity, out index))
        {
            return false;
        }

        map = _maps[index];

        return true;
    }

    public bool IsRejectedByReader(string entity) => _rejectedByReader.Contains(entity);

    /// <summary>Whether the entity has a root mapping that an earlier step refused.</summary>
    public bool IsMappedWithoutMap(string entity) =>
        IsRejectedByReader(entity)
        || (
            Targets.ContainsKey(entity)
            && !_results.Any(result => result.Subclass?.EntityIdentity == entity)
        );

    /// <summary>A mapping that took metadata from another stands only if that one does.</summary>
    public void DependsOn(int index, int on) => _dependencies.Add((index, on));

    public void PropagateRejections()
    {
        while (RejectDependentsOnce()) { }
    }

    public void Replace(int index, ManyToManyMap collection)
    {
        var map = _maps[index];

        _maps[index] = map with
        {
            ManyToMany = EquatableArray.From(
                map.ManyToMany.Select(other => other.Index == collection.Index ? collection : other)
            ),
        };
    }

    public void Reject(int index) => _rejected.Add(index);

    public void Report(
        int index,
        DiagnosticDescriptor descriptor,
        ManyToManyMap collection,
        params string[] arguments
    )
    {
        Reject(index);

        if (!_diagnostics.TryGetValue(index, out var list))
        {
            list = [];
            _diagnostics.Add(index, list);
        }

        list.Add(
            PipelineDiagnostic.OfSpan(descriptor, collection.Call, EquatableArray.From(arguments))
        );
    }

    // Every pair is visited: Any() would stop at the first rejection and Count() reads as a query.
    private bool RejectDependentsOnce()
    {
        var changed = false;

        foreach (var (index, on) in _dependencies)
        {
            changed |= _rejected.Contains(on) && _rejected.Add(index);
        }

        return changed;
    }

    public EquatableArray<MappingResult> Resolved() =>
        EquatableArray.From(
            _results.Select(
                (result, index) =>
                    !_maps.TryGetValue(index, out var map) ? result
                    : _rejected.Contains(index)
                        ? result with
                        {
                            Map = null,
                            Diagnostics = _diagnostics.TryGetValue(index, out var found)
                                ? EquatableArray.From(result.Diagnostics.Concat(found))
                                : result.Diagnostics,
                        }
                    : result with { Map = map }
            )
        );

    public static string Quoted(IEnumerable<ManyToManyMap> collections) =>
        string.Join(", ", collections.Select(collection => $"'{collection.FieldName}'"));
}
