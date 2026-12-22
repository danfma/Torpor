using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the members of the runtime contract that move the version of a tracked entity. The version
/// is one of the root's columns, so a hierarchy writes them once.
/// </summary>
internal sealed class VersionLifecycleWriter(CodeWriter code, EmittedEntity entity, string contract)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string Sink = $"{TorporRuntime.ParameterSink} sink";

    private static string ColumnMapParameters =>
        $"{GeneratedSyntax.DataReader} {ReaderParameter}, TColumns {ColumnsParameter}";

    /// <summary>
    /// The version member alone takes the current row's version; an entity with no version throws,
    /// so the session cannot be asked for it by mistake.
    /// </summary>
    public void WriteRefreshVersion()
    {
        code.Line(InheritDoc);

        code.Open(
            $"static void {contract}.RefreshVersion<TColumns>({entity.EntityType} entity, {ColumnMapParameters})"
        );

        if (entity.Version is not { } version)
        {
            var message = GeneratedSyntax.Literal(
                $"{entity.Map.EntityDisplayName} has no version, so a refresh of its version has nothing to read."
            );

            code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
            code.Close();

            return;
        }

        var row = ColumnReadExpression.WriteOrdinalAndRead(
            code,
            version.Map,
            version.Ordinal,
            entity.Table
        );

        code.Line($"{version.Value} = {row};");
        code.Close();
    }

    /// <summary>
    /// Compares the version column of the current row with the entity's version in its stored
    /// provider type (ADR-0020, ADR-0030), matching the <c>WHERE</c> criterion; an unversioned
    /// entity always agrees with its row, and a null version never matches.
    /// </summary>
    public void WriteMatchesRowVersion()
    {
        var parameters = $"{entity.EntityType} entity, {ColumnMapParameters}";

        code.Line(InheritDoc);
        code.Open($"static bool {contract}.MatchesRowVersion<TColumns>({parameters})");

        if (entity.Version is not { } version)
        {
            code.Line("return true;");
            code.Close();

            return;
        }

        if (version.Map.NullHandling == NullHandling.ReadAsNull)
        {
            code.Open($"if ({version.Value} is not {{ }} current)");
            code.Line("return false;");
            code.Close();
            code.Line();

            var (nullableOrdinal, nullableRow) = ColumnReadExpression.WriteOrdinalAndReadProvider(
                code,
                version.Map,
                version.Ordinal
            );

            code.Line(
                $"return !{ReaderParameter}.IsDBNull({nullableOrdinal}) && {version.Map.ToProviderValue("current")} == {nullableRow};"
            );

            code.Close();

            return;
        }

        var (ordinal, row) = ColumnReadExpression.WriteOrdinalAndReadProvider(
            code,
            version.Map,
            version.Ordinal
        );

        code.Line(
            $"return !{ReaderParameter}.IsDBNull({ordinal}) && {version.Map.ToProviderValue(version.Value)} == {row};"
        );

        code.Close();
    }

    /// <summary>
    /// Binds the current version for the <c>DELETE</c> predicate (ADR-0010); empty for an unversioned
    /// entity, which the JIT inlines away.
    /// </summary>
    public void WriteBindVersion()
    {
        code.Line(InheritDoc);
        code.Open($"static void {contract}.BindVersion({entity.EntityType} entity, {Sink})");
        VersionBinding.WriteCurrentVersion(code, entity.Version, entity.Table);
        code.Close();
    }

    /// <summary>
    /// Moves the version to the value the accepted write stored (ADR-0010); empty for an unversioned
    /// entity.
    /// </summary>
    public void WriteAdvanceVersion()
    {
        code.Line(InheritDoc);
        code.Open($"static void {contract}.AdvanceVersion({entity.EntityType} entity)");

        if (entity.Version is { IsGenerated: false } version)
        {
            if (version.Map.Conversion is null)
            {
                code.Line($"unchecked {{ {version.Value}++; }}");
            }
            else if (version.Map.NullHandling == NullHandling.ReadAsNull)
            {
                var next = $"unchecked({version.Map.ToProviderValue("current")} + 1)";

                code.Open($"if ({version.Value} is {{ }} current)");
                code.Line($"{version.Value} = {version.Map.ReadValue(next, entity.Table)};");
                code.Close();
            }
            else
            {
                var next = $"unchecked({version.Map.ToProviderValue(version.Value)} + 1)";

                code.Line($"{version.Value} = {version.Map.ReadValue(next, entity.Table)};");
            }
        }

        code.Close();
    }

    /// <summary>
    /// Stores the version a database-generated version got from its accepted write (ADR-0016); empty
    /// for every counter or unversioned entity.
    /// </summary>
    public void WriteAcceptGeneratedVersion()
    {
        code.Line(InheritDoc);

        code.Open(
            $"static void {contract}.AcceptGeneratedVersion({entity.EntityType} entity, uint version)"
        );

        if (entity.Version is { IsGenerated: true } generated)
        {
            code.Line($"{generated.Value} = {generated.Map.ReadValue("version", entity.Table)};");
        }

        code.Close();
    }

    /// <summary>
    /// Sets the seed of a nullable counter version after an accepted <c>INSERT</c> (ADR-0030);
    /// empty for every other entity.
    /// </summary>
    public void WriteAcceptInsertedVersion()
    {
        code.Line(InheritDoc);

        code.Open($"static void {contract}.AcceptInsertedVersion({entity.EntityType} entity)");

        if (
            entity.Version is { IsGenerated: false } version
            && version.Map.NullHandling == NullHandling.ReadAsNull
        )
        {
            code.Open($"if ({version.Value} is null)");

            code.Line(
                $"{version.Value} = {version.Map.ReadValue(VersionBinding.CounterSeed(version.Map), entity.Table)};"
            );

            code.Close();
        }

        code.Close();
    }

    /// <summary>
    /// Verifies before commit that a returned generated version converts cleanly (ADR-0030); empty
    /// for every unconverted, counter or unversioned entity, which the JIT inlines away.
    /// </summary>
    public void WriteVerifyGeneratedVersion()
    {
        code.Line(InheritDoc);
        code.Open($"static void {contract}.VerifyGeneratedVersion(uint version)");

        if (
            entity.Version is { IsGenerated: true } generated
            && generated.Map.Conversion is not null
        )
        {
            code.Line($"_ = {generated.Map.ReadValue("version", entity.Table)};");
        }

        code.Close();
    }
}
