using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sql;
using PageContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Pages.PagePersistence,
    Torpor.Samples.Tests.Pages.Page,
    string,
    Torpor.Samples.Tests.Pages.PageSnapshot
>;

namespace Torpor.Samples.Tests.Pages;

public sealed class PagePersistenceTests
{
    [Test]
    public async Task HydratesAReferenceTypeIdentifier()
    {
        using var reader = new RowReader([("slug", "intro"), ("title", "Introduction")]);

        reader.Read();

        var page = PageContract.Load(reader);

        await Assert.That(page.Slug).IsEqualTo("intro");
        await Assert.That(reader.ValueReads).IsEqualTo(0);
    }

    [Test]
    public async Task RejectsANullIdentifierColumn()
    {
        using var reader = new RowReader([("slug", DBNull.Value), ("title", "Introduction")]);

        reader.Read();

        await Assert
            .That(() => PageContract.Load(reader))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("slug");
    }

    [Test]
    public async Task BindsTheIdentifierAsAString()
    {
        var binder = new RecordingBinder();

        PageContract.BindId("intro", binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo("String:intro");
    }

    [Test]
    public async Task RejectsANullIdentifierOnEveryBindingPath()
    {
        var binder = new RecordingBinder();
        var page = new Page(null!, "Introduction");

        await Assert
            .That(() => PageContract.BindId(null!, binder.Sink()))
            .Throws<InvalidOperationException>();

        await Assert
            .That(() => PageContract.BindInsert(page, binder.Sink()))
            .Throws<InvalidOperationException>();

        await Assert
            .That(() =>
                PageContract.BindUpdate(
                    page,
                    new ColumnSet().With(1),
                    VersionWrite.Checked,
                    binder.Sink()
                )
            )
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task TracksTheTitleButNeverTheSlug()
    {
        var page = new Page("intro", "Introduction");
        var snapshot = PageContract.Capture(page);

        page.Retitle("Welcome");

        await Assert.That(PageContract.ChangedOrdinals(page, snapshot)).IsEqualTo("1");
    }
}
