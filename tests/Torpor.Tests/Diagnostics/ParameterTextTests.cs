using System;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sql;

namespace Torpor.Tests.Diagnostics;

/// <summary>How the statement log writes parameters (ADR-0028, Decision 4, "Masking").</summary>
public sealed class ParameterTextTests
{
    private static readonly byte[] Bytes = [1, 2, 3];
    private static readonly int[] Numbers = [1, 2];

    [Test]
    public async Task MaskedParametersReadNoValue()
    {
        var parameters = Parameters(new ThrowingValue(), null);

        await Assert
            .That(ParameterText.Of(parameters, PlaceholderStyle.Positional, values: false))
            .IsEqualTo("$1=?, $2=?");
    }

    [Test]
    public async Task NoParametersIsEmpty()
    {
        await Assert
            .That(ParameterText.Of(new ListParameters(), PlaceholderStyle.Positional, values: true))
            .IsEqualTo("");
    }

    [Test]
    public async Task ValuesAreWrittenInTheInvariantCultureAndTextIsQuoted()
    {
        var parameters = Parameters(
            "it's",
            42,
            1.5m,
            true,
            null,
            DBNull.Value,
            Bytes,
            Guid.Parse("0b1d6f4a-0000-4000-8000-000000000001"),
            new DateTime(2026, 12, 11, 10, 30, 0, DateTimeKind.Utc),
            'x',
            Numbers
        );

        await Assert
            .That(ParameterText.Of(parameters, PlaceholderStyle.Named, values: true))
            .IsEqualTo(
                "@p0='it''s', @p1=42, @p2=1.5, @p3=true, @p4=NULL, @p5=NULL, @p6=<3 bytes>, "
                    + "@p7='0b1d6f4a-0000-4000-8000-000000000001', @p8='2026-12-11T10:30:00.0000000Z', "
                    + "@p9='x', @p10={1, 2}"
            );
    }

    private static ListParameters Parameters(params object?[] values)
    {
        var parameters = new ListParameters();

        foreach (var value in values)
        {
            parameters.Add(
                value is ThrowingValue ? new ThrowingParameter() : new ValueParameter(value)
            );
        }

        return parameters;
    }

    private sealed class ThrowingValue;

    /// <summary>A parameter whose value cannot be read: masking must not try.</summary>
    private sealed class ThrowingParameter : System.Data.Common.DbParameter
    {
        public override System.Data.DbType DbType { get; set; }

        public override System.Data.ParameterDirection Direction { get; set; }

        public override bool IsNullable { get; set; }

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string ParameterName { get; set; } = "";

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public override string SourceColumn { get; set; } = "";

        public override object? Value
        {
            get => throw new InvalidOperationException("The value was read.");
            set { }
        }

        public override bool SourceColumnNullMapping { get; set; }

        public override int Size { get; set; }

        public override void ResetDbType() { }
    }
}
