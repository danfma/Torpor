using System;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The insert binder of a key-owning child whose owner key shares a column with it (ADR-0026,
/// Decision 4): the child's columns pass, the owner key's shared leaves are compared and dropped.
/// </summary>
public sealed class SharedOwnerKeyCheckTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public async Task TheOwnerKeyWritesOnlyItsOwnLeavesWhenTheSharedOneMatches()
    {
        var binder = new RecordingBinder();
        var check = Check();
        var sink = new ParameterSink(new InertParameters(), check.Start(binder));

        BindInsert(check, sink, child: Tenant, owner: Tenant);
        check.Verify("the link");

        await Assert
            .That(string.Join(" | ", binder.Calls))
            .IsEqualTo($"Add<Guid>({Tenant}) | Add<String>(tutor) | Add<Int32>(7)");
    }

    [Test]
    public async Task AnOwnerKeyWithAnotherValueInTheSharedColumnIsRefused()
    {
        var check = Check();
        var sink = new ParameterSink(new InertParameters(), check.Start(new RecordingBinder()));

        BindInsert(check, sink, child: Tenant, owner: Other);

        await Assert
            .That(() => check.Verify("the link"))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("'tenant_id'")
            .And.WithMessageContaining("Group._links");
    }

    [Test]
    public async Task ANextInsertStartsAfresh()
    {
        var binder = new RecordingBinder();
        var check = Check();
        var sink = new ParameterSink(new InertParameters(), check);

        check.Start(binder);
        BindInsert(check, sink, child: Tenant, owner: Other);
        check.Start(binder);
        BindInsert(check, sink, child: Other, owner: Other);

        await Assert.That(() => check.Verify("the link")).ThrowsNothing();
    }

    private static void BindInsert(
        SharedOwnerKeyCheck check,
        ParameterSink sink,
        Guid child,
        Guid owner
    )
    {
        sink.Add(child);
        sink.Add("tutor");
        check.BeginOwnerKey();
        sink.Add(owner);
        sink.Add(7);
    }

    private static SharedOwnerKeyCheck Check()
    {
        var shape = EntityShape
            .Create(TableName.From("links"), ["tenant_id", "role"], ["tenant_id"])
            .WithOwnerKey("group_id");

        return new SharedOwnerKeyCheck(
            new OwnerKeyEdge(
                KeyColumns.Of("tenant_id", "group_id"),
                "Group",
                "_links",
                shape,
                [0, -1]
            )
        );
    }
}
