namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A child of a class group's key-owning collection (ADR-0019, ADR-0026): it maps its own
/// <c>tenant_id</c> as a key leaf and does not know its class group.
/// </summary>
public sealed class StaffLink
{
    private readonly StaffLinkKey _id;
    private string _role;

    private StaffLink() => _role = "";

    public StaffLink(StaffLinkKey id, string role)
    {
        _id = id;
        _role = role;
    }

    public StaffLinkKey Id => _id;

    public string Role => _role;

    public void ChangeRole(string role) => _role = role;
}
