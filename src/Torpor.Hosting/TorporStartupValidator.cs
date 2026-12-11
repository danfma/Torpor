using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Torpor.Sessions;

namespace Torpor.Hosting;

/// <summary>
/// Builds the session factory when the host starts, which compiles and verifies the mappings, and,
/// with <see cref="TorporOptions.ValidateSchemaOnStart"/>, compares them with the database
/// (ADR-0029), so a mismatch fails startup.
/// </summary>
internal sealed class TorporStartupValidator(IServiceProvider services, bool validateSchema)
    : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        var factory = services.GetRequiredService<SessionFactory>();

        if (validateSchema)
        {
            await factory.ValidateSchemaAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
