using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// The command text Torpor sends for each filter combination, read from the statement activity of a
/// factory of its own, so the measured factory traces nothing.
/// </summary>
internal static class CommandTexts
{
    public static async Task<IReadOnlyList<string>> OfAsync(
        NpgsqlDataSource source,
        MeasuredShape shape,
        int rows
    )
    {
        var texts = new List<string>();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(source),
            TorporMappings.AddTo,
            TenantIsolation.None,
            new SessionDiagnostics { TraceStatementText = true }
        );

        using var listener = new ActivityListener
        {
            ShouldListenTo = activitySource =>
                activitySource.Name == TorporDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.GetTagItem("db.query.text") is string text)
                {
                    texts.Add(text);
                }
            },
        };

        ActivitySource.AddActivityListener(listener);

        foreach (var bits in Enumerable.Range(0, FilterCombination.Count))
        {
            await shape.RunAsync(factory, FilterCombination.From(bits), rows);
        }

        return
            texts.Count == FilterCombination.Count
            && texts.Distinct(StringComparer.Ordinal).Count() == texts.Count
            ? texts
            : throw new InvalidOperationException(
                $"Expected {FilterCombination.Count} distinct texts, traced {texts.Count}."
            );
    }
}
