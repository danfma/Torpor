using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

public sealed class DatabaseTypeNameTests
{
    [Test]
    public async Task AnUnqualifiedNameHasNoSchema()
    {
        var name = DatabaseTypeName.From("Mood");

        await Assert.That(name.Schema).IsNull();
        await Assert.That(name.Name).IsEqualTo("Mood");
        await Assert.That(name.ToString()).IsEqualTo("Mood");
    }

    [Test]
    public async Task AQualifiedNameSplitsAtItsDot()
    {
        var name = DatabaseTypeName.From("billing.order_status");

        await Assert.That(name.Schema).IsEqualTo("billing");
        await Assert.That(name.Name).IsEqualTo("order_status");
        await Assert.That(name.ToString()).IsEqualTo("billing.order_status");
    }

    [Test]
    public async Task TheSameTypeSpelledTwoWaysIsTwoNames()
    {
        await Assert
            .That(DatabaseTypeName.From("mood"))
            .IsNotEqualTo(DatabaseTypeName.From("public.mood"));
        await Assert.That(DatabaseTypeName.From("a.b")).IsEqualTo(DatabaseTypeName.From("a.b"));
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("a.b.c")]
    [Arguments(".a")]
    [Arguments("a.")]
    public async Task ABlankNameOrOneWithAnEmptyPartOrTooManyDotsIsRefused(string text)
    {
        await Assert.That(() => DatabaseTypeName.From(text)).Throws<ArgumentException>();
    }

    [Test]
    public async Task ADefaultNameNamesNothing()
    {
        await Assert.That(default(DatabaseTypeName).ToString()).IsEqualTo("");
    }
}
