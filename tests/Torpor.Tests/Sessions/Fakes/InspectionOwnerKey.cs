using Torpor.Sessions.Collections;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class InspectionOwnerKey : ICollectionOwnerKey
{
    public object Identify(object owner) => "owner";

    public void Bind(object owner, ParameterSink sink) { }

    public void BindForInsert(object owner, ParameterSink sink) { }
}
