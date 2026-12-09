namespace Torpor.Samples.Tests.Vaults;

/// <summary>
/// A versioned entity identified by a string, so a database with a case-insensitive key can answer
/// one identifier with the row tracked under another.
/// </summary>
public sealed class Vault
{
    private readonly string _code;
    private string _label;

    public Vault(string code, string label)
    {
        _code = code;
        _label = label;
    }

    private Vault()
    {
        _code = "";
        _label = "";
    }

    public string Code => _code;

    public string Label => _label;

    public int Version { get; private set; }

    public void Relabel(string label) => _label = label;
}
