using Torpor.Mapping;

namespace Torpor.Samples.Tests.Vaults;

public sealed class VaultMapping : ClassMapping<Vault>
{
    public VaultMapping()
    {
        Table("vaults");
        Id<string>("_code");
        Field<string>("_label");
        Version(vault => vault.Version);
    }
}
