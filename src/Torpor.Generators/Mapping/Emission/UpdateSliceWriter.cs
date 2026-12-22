using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the body that binds a full checked update of several rows of one class as pooled column
/// array slices (ADR-0033), in the parameter order of <c>BindUpdate</c>.
/// </summary>
internal sealed class UpdateSliceWriter(CodeWriter code, EmittedEntity entity)
{
    /// <summary>The parameters every column-array binding takes after what selects the class.</summary>
    public static string Parameters(string entityType) =>
        $"global::System.ReadOnlySpan<{entityType}> entities, global::System.Guid? tenant, global::System.Data.Common.DbParameterCollection parameters, {TorporRuntime.ColumnArrayBinder} binder";

    /// <summary>Writes the body; <paramref name="writeEntity"/> declares the local <c>entity</c> of row <c>i</c>.</summary>
    public void Write(Action writeEntity)
    {
        var slices = Slices();

        code.Line("var count = entities.Length;");
        code.Line($"var rentals = new {TorporRuntime.ColumnSliceRentals}({slices.Count}, count);");
        code.Line();
        code.Open("try");

        foreach (var slice in slices)
        {
            code.Line($"var {slice.Local} = rentals.Rent<{slice.ArrayElementType}>(count);");
        }

        code.Line();
        code.Open("for (var i = 0; i < count; i++)");
        writeEntity();

        if (entity.Map.Tenant is not null)
        {
            code.Line();
            code.Open("if (tenant is { } expectedTenant)");

            code.Line(
                $"EnsureTenantCore(entity, expectedTenant, {TorporRuntime.TenantAssignment}.Verify, {TorporRuntime.TenantOperations}.WriteBinding);"
            );

            code.Close();
        }

        code.Line();

        foreach (var slice in slices)
        {
            WriteAssignment(slice);
        }

        code.Close();
        code.Line();

        foreach (var slice in slices)
        {
            code.Line(
                $"binder.{slice.BindMethod}<{slice.BareProviderType}>(parameters, new global::System.ArraySegment<{slice.ArrayElementType}>({slice.Local}, 0, count));"
            );
        }

        code.Line();
        code.Line("return rentals.BuildLease();");
        code.Close();
        code.Open("catch");
        code.Line("rentals.Dispose();");
        code.Line();
        code.Line("throw;");
        code.Close();
    }

    private List<SliceColumn> Slices()
    {
        var slices = new List<SliceColumn>();

        foreach (var column in entity.UpdatableColumns)
        {
            slices.Add(SliceColumn.ForValue(slices.Count, column, "value" + column.Ordinal));
        }

        if (entity.Version is { IsGenerated: false } counter)
        {
            slices.Add(SliceColumn.ForNextCounter(slices.Count, counter, "next" + counter.Ordinal));
        }

        foreach (var key in entity.Identity.Columns.ToList())
        {
            slices.Add(SliceColumn.ForValue(slices.Count, key, "key" + key.Ordinal));
        }

        if (entity.Version is { } expected)
        {
            slices.Add(SliceColumn.ForValue(slices.Count, expected, "exp" + expected.Ordinal));
        }

        return slices;
    }

    private void WriteAssignment(SliceColumn slice)
    {
        var column = slice.Column;

        if (slice.IsNextCounter)
        {
            if (column.Map.NullHandling == NullHandling.ReadAsNull)
            {
                code.Open($"if ({column.Value} is {{ }} {slice.ValueLocal})");
                WriteNextCounterAssignment(slice, slice.ValueLocal);
                code.Close();
                code.Open("else");
                code.Line($"{slice.Local}[i] = null;");
                code.Close();

                return;
            }

            WriteNextCounterAssignment(slice, column.Value);

            return;
        }

        switch (column.Map.NullHandling)
        {
            case NullHandling.ReadAsNull:
                code.Open($"if ({column.Value} is {{ }} {slice.ValueLocal})");
                code.Line($"{slice.Local}[i] = {column.Map.ToProviderValue(slice.ValueLocal)};");
                code.Close();
                code.Open("else");
                code.Line($"{slice.Local}[i] = null;");
                code.Close();

                break;

            case NullHandling.Reject:
                var checkedValue =
                    $"{column.Value} ?? throw {ColumnBinding.NullFieldError(column.Map, entity.Table)}";

                code.Line($"{slice.Local}[i] = {column.Map.ToProviderValue(checkedValue)};");

                break;

            default:
                code.Line($"{slice.Local}[i] = {column.Map.ToProviderValue(column.Value)};");

                break;
        }
    }

    private void WriteNextCounterAssignment(SliceColumn slice, string currentValue)
    {
        var column = slice.Column;
        var next = $"unchecked({column.Map.ToProviderValue(currentValue)} + 1)";

        if (column.Map.Conversion is not null)
        {
            var nextValue = "nextValue" + column.Ordinal;

            code.Line($"var {nextValue} = {next};");
            code.Line($"_ = {column.Map.ReadValue(nextValue, entity.Table)};");
            code.Line($"{slice.Local}[i] = {nextValue};");

            return;
        }

        code.Line($"{slice.Local}[i] = {next};");
    }

    private sealed record SliceColumn(
        int Index,
        BoundColumn Column,
        string ValueLocal,
        bool IsNextCounter
    )
    {
        public string Local => "slice" + Index;

        public string BareProviderType => Column.Map.ProviderType.TrimEnd('?');

        public bool IsNullable => Column.Map.NullHandling == NullHandling.ReadAsNull;

        public string ArrayElementType => IsNullable ? BareProviderType + "?" : BareProviderType;

        public string BindMethod =>
            !IsNullable ? "AddSlice"
            : Column.Map.ProviderIsReference ? "AddNullableReferenceSlice"
            : "AddNullableValueSlice";

        public static SliceColumn ForValue(int index, BoundColumn column, string valueLocal) =>
            new(index, column, valueLocal, IsNextCounter: false);

        public static SliceColumn ForNextCounter(
            int index,
            BoundColumn column,
            string valueLocal
        ) => new(index, column, valueLocal, IsNextCounter: true);
    }
}
