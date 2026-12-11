using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Testing.Publishing.Keys;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Publishing;

/// <summary>
/// A key-only member (ADR-0022, Decision 3) over the fake database: hydration and the write of the
/// key as a scalar column would, the edge that still ranks the flush, and the set-both-sides check
/// with a key-only back-reference in each state.
/// </summary>
public sealed class KeyOnlyReferenceTests
{
    private static readonly Guid VoucherGuid = Guid.Parse("1f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid OtherGuid = Guid.Parse("2f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid RedemptionGuid = Guid.Parse(
        "3f9619ff-8b86-d011-b42d-00c04fc964ff"
    );

    private const string SetVoucher =
        "UPDATE \"redemptions\" SET \"voucher_id\" = $1 WHERE \"id\" = $2";

    [Test]
    public async Task HydrationReadsTheKeyIntoTheFieldAndNullIntoNothing()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", RedemptionGuid), ("voucher_id", VoucherGuid)]);
        scenario.Database.ReturnsRow([("id", OtherGuid), ("voucher_id", null)]);

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(session.Get<Redemption, Guid>(RedemptionGuid)!.VoucherId)
            .IsEqualTo(VoucherGuid);
        await Assert.That(session.Get<Redemption, Guid>(OtherGuid)!.VoucherId).IsNull();
    }

    [Test]
    public async Task APointedAtKeyIsWrittenAsAScalarColumnAndTheSameKeyDoesNotDirtyTheRow()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", RedemptionGuid), ("voucher_id", VoucherGuid)]);

        await using var session = scenario.Factory.OpenSession();
        var redemption = session.Get<Redemption, Guid>(RedemptionGuid)!;

        redemption.Redeem(VoucherGuid);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);

        redemption.Redeem(OtherGuid);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SetVoucher);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{OtherGuid} | Guid:{RedemptionGuid}");
    }

    [Test]
    public async Task ClearingTheKeyWritesNull()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", RedemptionGuid), ("voucher_id", VoucherGuid)]);

        await using var session = scenario.Factory.OpenSession();

        session.Get<Redemption, Guid>(RedemptionGuid)!.Withdraw();
        session.Flush();

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:NULL | Guid:{RedemptionGuid}");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task TheEdgeStillRanksTheFlushSoTheVoucherIsInsertedBeforeItsRedemption(
        bool childFirst
    )
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var voucher = new Voucher(VoucherGuid, "WELCOME");
        var redemption = new Redemption(RedemptionGuid);

        voucher.Redeem(redemption);

        if (childFirst)
        {
            session.Add(voucher);
            session.Add(redemption);
        }
        else
        {
            session.Add(redemption);
            session.Add(voucher);
        }

        session.Flush();

        var written = scenario.Database.Commands.Select(command => command.Sql).ToArray();

        await Assert.That(written[0]).StartsWith("INSERT INTO \"vouchers\"");
        await Assert.That(written[1]).StartsWith("INSERT INTO \"redemptions\"");
    }

    [Test]
    public async Task AMemberThatDoesNotPointBackWithItsKeyFailsTheFlushBeforeAnySql()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var voucher = new Voucher(VoucherGuid, "WELCOME");

        voucher.AddToTheCollectionOnly(new Redemption(RedemptionGuid));
        session.Add(voucher);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_redemptions")
            .And.WithMessageContaining("Set both sides");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AMemberThatPointsAtAnotherVoucherByKeyFailsTheFlushNamingBothKeys()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var voucher = new Voucher(VoucherGuid, "WELCOME");
        var redemption = new Redemption(RedemptionGuid);

        redemption.Redeem(OtherGuid);
        voucher.AddToTheCollectionOnly(redemption);
        session.Add(voucher);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(OtherGuid.ToString())
            .And.WithMessageContaining(VoucherGuid.ToString());
    }

    private static SessionScenario Scenario() =>
        new(catalog =>
        {
            catalog.Add<VoucherPersistence, Voucher, Guid, VoucherSnapshot>();
            catalog.Add<RedemptionPersistence, Redemption, Guid, RedemptionSnapshot>();
        });
}
