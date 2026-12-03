namespace Torpor.Samples.Tests.Shipments;

/// <summary>A value object with nullable members, flattened into its owner's columns.</summary>
public readonly record struct Address
{
    private Address(string street, string? complement, int? floor)
    {
        Street = street;
        Complement = complement;
        Floor = floor;
    }

    public string Street { get; }

    public string? Complement { get; }

    public int? Floor { get; }

    public static Address From(string street, string? complement, int? floor) =>
        new(street, complement, floor);
}
