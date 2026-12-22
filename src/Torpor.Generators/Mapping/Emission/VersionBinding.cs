using System;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>The statements that bind a version, for an <c>UPDATE</c>, its column arrays and a <c>DELETE</c>.</summary>
internal static class VersionBinding
{
    /// <summary>The value the first <c>INSERT</c> of a nullable counter writes (ADR-0030).</summary>
    public static string CounterSeed(MappedColumn column) =>
        column.ProviderType == "long" ? "1L" : "1";

    /// <summary>Writes what <paramref name="write"/> emits under <c>if (version == VersionWrite.Checked)</c>.</summary>
    public static void WriteWhenChecked(CodeWriter code, Action write)
    {
        code.Open($"if (version == {TorporRuntime.VersionWrite}.Checked)");
        write();
        code.Close();
    }

    /// <summary>
    /// Binds a non-null counter version's next value (<c>old + 1</c>), pre-validating with
    /// <c>FromProvider</c> when converted so a failing converter rejects the statement before execution.
    /// </summary>
    public static void WriteNextCounterValue(
        CodeWriter code,
        BoundColumn version,
        string currentValue,
        string table
    )
    {
        var next = $"unchecked({version.Map.ToProviderValue(currentValue)} + 1)";

        if (version.Map.Conversion is not null)
        {
            var nextValue = "nextValue" + version.Ordinal;

            code.Line($"var {nextValue} = {next};");
            code.Line($"_ = {version.Map.ReadValue(nextValue, table)};");
            code.Line($"{version.Map.BindValue(nextValue)};");

            return;
        }

        code.Line($"{version.Map.BindValue(next)};");
    }

    /// <summary>
    /// Binds the current version for a predicate. A counter goes through its column binding; a
    /// generated version (ADR-0016, Decision 3) is bound as <c>int4</c>, the bits of its <c>uint</c>,
    /// because PostgreSQL compares <c>xid = int4</c> and the predicate stays free of a driver's type
    /// name (ADR-0030, Decision 2 keeps it so).
    /// </summary>
    public static void WriteCurrentVersion(CodeWriter code, BoundColumn? version, string table)
    {
        switch (version)
        {
            case { IsGenerated: true } generated:
                if (generated.Map.NullHandling == NullHandling.ReadAsNull)
                {
                    var local = "value" + generated.Ordinal;

                    code.Open($"if ({generated.Value} is {{ }} {local})");

                    code.Line(
                        $"sink.Add<int>(unchecked((int){generated.Map.ToProviderValue(local)}));"
                    );

                    code.Close();
                    code.Open("else");
                    code.Line("sink.AddNull<int>();");
                    code.Close();
                }
                else
                {
                    code.Line(
                        $"sink.Add<int>(unchecked((int){generated.Map.ToProviderValue(generated.Value)}));"
                    );
                }

                break;

            case { } counter:
                ColumnBinding.Write(code, counter.Map, counter.Value, counter.Ordinal, table);

                break;
        }
    }
}
