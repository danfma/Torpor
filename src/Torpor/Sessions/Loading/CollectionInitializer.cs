using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Loading;

/// <summary>
/// <c>Initialize</c> of a collection over several owners (ADR-0022, Decision 4): ADR-0017's fetch of
/// the collections, run over the given owners instead of a query's result, so one
/// <c>fk = ANY($1)</c> statement loads every owner's bag and the empty ones are initialized.
/// </summary>
internal sealed class CollectionInitializer : AssociationInitializer
{
    private readonly FetchedAssociation _fetch;
    private readonly IReadOnlyList<object> _owners;
    private readonly InitializationScope _scope;

    public CollectionInitializer(
        FetchedAssociation fetch,
        IReadOnlyList<object> owners,
        InitializationScope scope
    )
    {
        _fetch = fetch;
        _owners = owners;
        _scope = scope;
    }

    public override void Run()
    {
        var staging = _scope.Staging();

        try
        {
            _fetch.Execute(_owners, staging);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        staging?.Publish();
        _fetch.Fill();
    }

    public override async ValueTask RunAsync(CancellationToken cancellationToken)
    {
        var staging = _scope.Staging();

        try
        {
            await _fetch.ExecuteAsync(_owners, staging, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        staging?.Publish();
        _fetch.Fill();
    }
}
