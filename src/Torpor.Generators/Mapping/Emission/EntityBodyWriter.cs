using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the bodies that depend on every member of one class: hydration, refresh, dirty checking
/// and the parameters of its statements. Signatures are the caller's; each body reads the local or
/// parameter <c>entity</c>.
/// </summary>
internal sealed class EntityBodyWriter(CodeWriter code, EmittedEntity entity)
{
    private const string OutOfRangeException = GeneratedSyntax.ArgumentOutOfRangeException;

    /// <summary>
    /// Creates the instance and fills it from the current row. The identifier comes from
    /// <c>ReadId</c>, so the key columns are neither read nor converted again (ADR-0006, Decision 8).
    /// </summary>
    public void WriteHydration(string instantiate)
    {
        code.Line($"var entity = {instantiate};");

        foreach (var member in entity.Members)
        {
            if (member.Map.IsIdentity)
            {
                code.Line($"{AccessorsClass}.{member.Map.AccessorName}(entity) = id;");

                continue;
            }

            member.Writer.WriteHydration(code, member.FirstOrdinal, entity.Table);
        }

        code.Line();
        code.Line("return entity;");
    }

    /// <summary>
    /// Overwrites a tracked entity with the current row (ADR-0023, Amendment 2): every member but
    /// the key. The row is hydrated into a new instance first, and only then are its members copied
    /// over the tracked one, so a converter that throws, or a NULL in a column that cannot hold it,
    /// leaves the tracked entity as it was. Collections are not part of a row and stay as they are.
    /// </summary>
    public void WriteRefresh(string instantiate, string target)
    {
        var members = entity.Members.Where(member => !member.Map.IsIdentity).ToList();

        code.Line($"var entity = {instantiate};");

        foreach (var member in members)
        {
            member.Writer.WriteHydration(code, member.FirstOrdinal, entity.Table);
        }

        code.Line();

        foreach (var member in members)
        {
            member.Writer.WriteCopyTo(code, target);
        }
    }

    /// <summary>
    /// Granularity is the member: a changed component sets all its columns. The identifier is the
    /// key, never an updatable column, so it is not compared; neither is the version, which the
    /// session maintains (ADR-0010).
    /// </summary>
    public void WriteChanges()
    {
        var compared = entity.Members.Where(member =>
            !member.Map.IsIdentity && !member.Map.IsVersion && !member.Map.IsTenant
        );

        code.Line($"var changes = default({TorporRuntime.ColumnSet});");

        foreach (var member in compared)
        {
            var additions = string.Concat(
                member.Columns.Select(column => $".With({column.Ordinal})")
            );

            code.Line();
            code.Open($"if ({Changed(member)})");
            code.Line($"changes = changes{additions};");
            code.Close();
        }

        code.Line();
        code.Line("return changes;");
    }

    /// <summary>
    /// Binds every column of an <c>INSERT</c> in ordinal order, the generated version excluded.
    /// <paramref name="discriminator"/> is the discriminator of a hierarchy, bound at its ordinal.
    /// </summary>
    public void WriteInsert(DiscriminatorBinding? discriminator = null)
    {
        var pending = discriminator;

        foreach (var column in entity.Columns.Where(column => !entity.IsGeneratedVersion(column)))
        {
            if (pending is not null && column.Ordinal > pending.Ordinal)
            {
                code.Line(pending.Statement);
                pending = null;
            }

            WriteInsertColumn(column);
        }

        if (pending is not null)
        {
            code.Line(pending.Statement);
        }
    }

    /// <summary>
    /// Binds in the order <c>EntityStatementSyntax.Update</c> numbers placeholders: the changed columns in
    /// ascending ordinal order (the <c>ColumnSet</c> enumerator's order), then, for a versioned entity
    /// that is not <c>VersionWrite.AlreadyWritten</c>, the next version, then the key, then the current
    /// version (ADR-0010). A generated version (ADR-0016) has no next value: the key is followed by the
    /// current version, bound as <c>int4</c>. A versioned entity accepts an empty set, which writes the
    /// version alone (ADR-0024).
    /// </summary>
    public void WriteUpdate()
    {
        var outOfRange = GeneratedSyntax.Literal(
            $"Not an updatable column ordinal of {entity.Table}."
        );

        var noChanges = GeneratedSyntax.Literal("An UPDATE needs at least one changed column.");

        var emptySet = entity.Version is null
            ? "changes.IsEmpty"
            : $"changes.IsEmpty && version == {TorporRuntime.VersionWrite}.AlreadyWritten";

        code.Open($"if ({emptySet})");
        code.Line($"throw new {GeneratedSyntax.ArgumentException}({noChanges}, nameof(changes));");
        code.Close();
        code.Line();
        code.Open("foreach (var ordinal in changes)");
        code.Open("switch (ordinal)");

        foreach (var column in entity.UpdatableColumns)
        {
            code.Open($"case {column.Ordinal}:");
            ColumnBinding.Write(code, column.Map, column.Value, column.Ordinal, entity.Table);
            code.Line("break;");
            code.Close();
        }

        code.Line("default:");
        code.Line($"    throw new {OutOfRangeException}(nameof(changes), ordinal, {outOfRange});");
        code.Close();
        code.Close();
        code.Line();

        if (entity.Version is { IsGenerated: false } version)
        {
            WriteNextVersion(version);
            code.Line();
        }

        foreach (var key in entity.Identity.Columns)
        {
            ColumnBinding.Write(code, key.Map, key.Value, key.Ordinal, entity.Table);
        }

        if (entity.Version is not null)
        {
            VersionBinding.WriteWhenChecked(code, () =>
                VersionBinding.WriteCurrentVersion(code, entity.Version, entity.Table)
            );
        }
    }

    private void WriteNextVersion(BoundColumn version) =>
        VersionBinding.WriteWhenChecked(code, () =>
        {
            if (version.Map.NullHandling != NullHandling.ReadAsNull)
            {
                VersionBinding.WriteNextCounterValue(code, version, version.Value, entity.Table);

                return;
            }

            var local = "next" + version.Ordinal;

            code.Open($"if ({version.Value} is {{ }} {local})");
            VersionBinding.WriteNextCounterValue(code, version, local, entity.Table);
            code.Close();
            code.Open("else");
            code.Line($"{version.Map.BindNull()};");
            code.Close();
        });

    private void WriteInsertColumn(BoundColumn column)
    {
        if (
            entity.Version is not { IsGenerated: false } version
            || column.Ordinal != version.Ordinal
            || column.Map.NullHandling != NullHandling.ReadAsNull
        )
        {
            ColumnBinding.Write(code, column.Map, column.Value, column.Ordinal, entity.Table);

            return;
        }

        var local = "value" + column.Ordinal;
        var seed = VersionBinding.CounterSeed(column.Map);

        code.Open($"if ({column.Value} is {{ }} {local})");
        code.Line($"{column.Map.BindValue(column.Map.ToProviderValue(local))};");
        code.Close();
        code.Open("else");

        if (column.Map.Conversion is not null)
        {
            // Validate seed conversion before sending SQL so a throwing converter never commits an INSERT.
            code.Line($"_ = {column.Map.ReadValue(seed, entity.Table)};");
        }

        code.Line($"{column.Map.BindValue(seed)};");
        code.Close();
    }

    private static string Changed(MemberEmission member)
    {
        var snapshot = $"snapshot.{member.Map.Name}";

        if (member.Writer.SnapshotChanged(snapshot) is { } changed)
        {
            return changed;
        }

        var comparer = $"{GeneratedSyntax.EqualityComparer}<{member.Map.SnapshotType}>.Default";

        return $"!{comparer}.Equals({member.Writer.SnapshotValue()}, {snapshot})";
    }
}

/// <summary>The statement that binds the discriminator of one concrete type, at its ordinal.</summary>
internal sealed record DiscriminatorBinding(int Ordinal, string Statement);
