using Torpor.Sql.Binding;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Binds what follows the key in a select of a collection's members: what narrows the rows to the
/// member type, then the tenant.
/// </summary>
internal interface ICollectionScopeBinder
{
    void BindScope(ParameterSink sink);
}
