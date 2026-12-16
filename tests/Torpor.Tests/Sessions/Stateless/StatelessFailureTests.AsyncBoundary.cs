using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The line the async forms draw (ADR-0033, Decision 2): what admission refuses throws from the call
/// itself, and every failure after admission faults the returned task, so the call returns a task
/// first. Each case here fails after admission, and the call must not throw.
/// </summary>
public sealed partial class StatelessFailureTests
{
    public enum AfterAdmission
    {
        Statement,
        Converter,
        TenantAtBinding,
        Acceptance,
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailureAfterAdmissionOfAMultipleCallFaultsTheTaskAndDoesNotThrowFromTheCall(
        [Matrix(
            AfterAdmission.Statement,
            AfterAdmission.Converter,
            AfterAdmission.TenantAtBinding,
            AfterAdmission.Acceptance
        )]
            AfterAdmission failing,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching
    )
    {
        var world = new StatelessWorld(
            tenanted: failing == AfterAdmission.TenantAtBinding,
            failsVersions: failing == AfterAdmission.Acceptance,
            batching: batching
        );
        await using var session = world.Open();
        var baskets = new[] { TenantBasket.Create(1), TenantBasket.Create(2) };
        var crates = StatelessInventory.Crates(2);

        Arm(world, failing, () => baskets[1].Tenant = StatelessWorld.Foreign);

        var started = Start(() =>
            failing == AfterAdmission.TenantAtBinding
                ? session.InsertMultipleAsync(baskets)
                : session.UpdateMultipleAsync(crates)
        );

        await AssertFaultsTheTask(started, failing);
    }

    [Test]
    [MatrixDataSource]
    public async Task AFailureAfterAdmissionOfASingleWriteFaultsTheTaskAndDoesNotThrowFromTheCall(
        [Matrix(
            AfterAdmission.Statement,
            AfterAdmission.Converter,
            AfterAdmission.TenantAtBinding,
            AfterAdmission.Acceptance
        )]
            AfterAdmission failing
    )
    {
        var world = new StatelessWorld(
            tenanted: failing == AfterAdmission.TenantAtBinding,
            failsVersions: failing == AfterAdmission.Acceptance
        );
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);
        var crate = new Crate(1, "title") { Version = 5 };

        Arm(world, failing, () => basket.Tenant = StatelessWorld.Foreign);

        var started = Start(() =>
            failing == AfterAdmission.TenantAtBinding
                ? session.InsertAsync(basket)
                : session.UpdateAsync(crate)
        );

        await AssertFaultsTheTask(started, failing);
    }

    private static void Arm(StatelessWorld world, AfterAdmission failing, Action changeTenant)
    {
        switch (failing)
        {
            case AfterAdmission.Statement:
                world.Driver.ExecuteFailure = StatelessWorld.Rejected;

                break;
            case AfterAdmission.Converter:
                world.Binder.FailsNext = true;

                break;
            case AfterAdmission.TenantAtBinding:
                // Once admitted, before the first statement is bound: the call holds the entity.
                world.Driver.BeforeCommandCreation = changeTenant;
                world.Binder.WhileBinding = changeTenant;

                break;
            default:
                VersionFailures.Arm(VersionStep.Advance);

                break;
        }
    }

    /// <summary>Starts the async call; what it throws, as opposed to what faults its task, is returned.</summary>
    private static (Task Task, Exception? Thrown) Start(Func<ValueTask> call)
    {
        try
        {
            return (call().AsTask(), null);
        }
        catch (Exception failure)
        {
            return (Task.CompletedTask, failure);
        }
    }

    private static async ValueTask AssertFaultsTheTask(
        (Task Task, Exception? Thrown) started,
        AfterAdmission failing
    )
    {
        await Assert.That(started.Thrown).IsNull();

        var faulted = await Capture(async () => await started.Task);

        await Assert.That(faulted).IsNotNull();

        var expected = failing switch
        {
            AfterAdmission.Statement => typeof(DbException),
            AfterAdmission.Converter => typeof(FormatException),
            AfterAdmission.TenantAtBinding => typeof(TenantMismatchException),
            _ => typeof(InvalidOperationException),
        };

        await Assert.That(faulted!.GetType()).IsAssignableTo(expected);
    }
}
