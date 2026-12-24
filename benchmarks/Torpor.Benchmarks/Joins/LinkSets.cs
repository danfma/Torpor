namespace Torpor.Benchmarks.Joins;

/// <summary>The links each measured operation writes: every operation has owners of its own.</summary>
internal static class LinkSets
{
    /// <summary>How many operations one measured invocation runs, each on other rows.</summary>
    public const int Operations = 32;

    private const int LinksOfEachOfManyOwners = 2;

    public static Link[][] Of(JoinKeyShape shape, int rows)
    {
        var linksPerOwner = shape == JoinKeyShape.ManyOwners ? LinksOfEachOfManyOwners : rows;
        var sets = new Link[Operations][];

        for (var operation = 0; operation < Operations; operation++)
        {
            sets[operation] = Set(operation * (rows / linksPerOwner), rows, linksPerOwner);
        }

        return sets;
    }

    private static Link[] Set(int firstOwner, int rows, int linksPerOwner)
    {
        var links = new Link[rows];

        for (var row = 0; row < rows; row++)
        {
            links[row] = new Link(firstOwner + (row / linksPerOwner), row % linksPerOwner);
        }

        return links;
    }
}
