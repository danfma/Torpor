using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

/// <summary>The placeholders a native query writes into its pooled buffer, in each driver style.</summary>
public sealed class PlaceholderWriterTests
{
    [Test]
    [Arguments(PlaceholderStyle.Positional, 0, "$1")]
    [Arguments(PlaceholderStyle.Positional, 41, "$42")]
    [Arguments(PlaceholderStyle.Positional, PlaceholderWriter.MaxIndex, "$2147483647")]
    [Arguments(PlaceholderStyle.Named, 0, "@p0")]
    [Arguments(PlaceholderStyle.Named, PlaceholderWriter.MaxIndex, "@p2147483646")]
    public async Task WritesThePlaceholderOfAnIndex(
        PlaceholderStyle style,
        int index,
        string expected
    )
    {
        var buffer = new char[PlaceholderWriter.MaxLength];

        var written = style.WritePlaceholder(buffer, index);

        await Assert.That(new string(buffer, 0, written)).IsEqualTo(expected);
    }

    [Test]
    public async Task AnUndefinedStyleIsRejected() =>
        await Assert
            .That(() =>
                ((PlaceholderStyle)7).WritePlaceholder(new char[PlaceholderWriter.MaxLength], 0)
            )
            .Throws<ArgumentOutOfRangeException>();

    [Test]
    [Arguments(-1)]
    [Arguments(int.MaxValue)]
    public async Task AnIndexOutOfRangeIsRejected(int index) =>
        await Assert
            .That(() =>
                PlaceholderStyle.Positional.WritePlaceholder(
                    new char[PlaceholderWriter.MaxLength],
                    index
                )
            )
            .Throws<ArgumentOutOfRangeException>();
}
