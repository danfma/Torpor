using System.Collections.Generic;

namespace Torpor.Sessions.Queries;

/// <summary>A materializer that explicitly identifies its returned parents, regardless of result shape.</summary>
internal interface IFetchingMaterializer<TResult> : IEntityMaterializer<TResult>
{
    void Stage(bool staged);

    IReadOnlyList<object> ParentsOf(TResult result);
}
