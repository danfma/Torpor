using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins;

/// <summary>Binds the target keys a flush links or unlinks, by their position.</summary>
internal interface IJoinKeys
{
    void BindInsert(int position, ParameterSink sink);

    void BindDelete(int position, ParameterSink sink);
}
