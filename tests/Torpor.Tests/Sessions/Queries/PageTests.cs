using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>The page a repository query takes as a control parameter (ADR-0023, Amendment 5).</summary>
public sealed class PageTests
{
    [Test]
    [Arguments(0, 0)]
    [Arguments(0, 10)]
    [Arguments(20, 10)]
    [Arguments(int.MaxValue, int.MaxValue)]
    public async Task APageSaysWhatItSkipsAndTakes(int skip, int take)
    {
        var page = Page.Of(skip, take);

        await Assert.That(page.Skip).IsEqualTo(skip);
        await Assert.That(page.Take).IsEqualTo(take);
    }

    [Test]
    [Arguments(-1, 10, "skip")]
    [Arguments(0, -1, "take")]
    public async Task ANegativeSkipOrTakeIsRefusedByName(int skip, int take, string name)
    {
        await Assert
            .That(() => Page.Of(skip, take))
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName(name);
    }

    /// <summary>Criteria accept <c>Take(0)</c>, so an unset page would silently read no row.</summary>
    [Test]
    public async Task TheDefaultIsNoPage()
    {
        var page = default(Page);

        await Assert
            .That(() => page.Skip)
            .Throws<InvalidOperationException>()
            .WithMessage("default(Page) is not a page; create one with Page.Of(skip, take).");

        await Assert.That(() => page.Take).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task TheDefaultIsNotTheEmptyFirstPage()
    {
        await Assert.That(Page.Of(0, 0)).IsNotEqualTo(default(Page));
        await Assert.That(Page.Of(5, 10)).IsEqualTo(Page.Of(5, 10));
    }

    [Test]
    public async Task APageIsPrintedByItsBoundsAndTheDefaultAsNoPage()
    {
        await Assert.That(Page.Of(5, 10).ToString()).IsEqualTo("Page { Skip = 5, Take = 10 }");
        await Assert.That(default(Page).ToString()).IsEqualTo("default(Page)");
    }
}
