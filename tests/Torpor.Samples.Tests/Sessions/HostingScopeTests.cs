using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Sessions;

public sealed class HostingScopeTests
{
    [Test]
    public async Task SynchronousScopeDisposalRollsBackAnOpenTransaction()
    {
        var scenario = new SessionScenario();
        var services = new ServiceCollection();

        services.AddScoped(_ => scenario.Factory.OpenSession());

        using var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        _ = session.BeginTransaction();

        scope.Dispose();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,close");
    }

    [Test]
    public async Task AsynchronousScopeDisposalRollsBackAnOpenTransaction()
    {
        var scenario = new SessionScenario();
        var services = new ServiceCollection();

        services.AddScoped(_ => scenario.Factory.OpenSession());

        await using var provider = services.BuildServiceProvider();
        var scope = provider.CreateAsyncScope();
        var session = scope.ServiceProvider.GetRequiredService<ISession>();

        _ = await session.BeginTransactionAsync();

        await scope.DisposeAsync();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,close");
    }
}
