using System;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The page of a repository query: how many rows to skip and how many to take at most
/// (ADR-0023, Amendment 5). A signature or <c>[Query]</c> method that returns a list takes one as
/// a parameter, recognized by its type, and applies it as the criteria's <c>Skip</c> and
/// <c>Take</c> do. A <c>[Sql]</c> method writes its own <c>LIMIT</c> and <c>OFFSET</c>.
/// </summary>
/// <remarks>
/// A page is stable only over a total order: without an <c>orderby</c> that tells every row apart,
/// the database may repeat or leave out rows from one page to the next. <c>default(Page)</c> is
/// not a page, and reading its bounds throws; <c>Page.Of(0, 0)</c> is the empty page.
/// </remarks>
public readonly record struct Page
{
    private readonly int _skip;
    private readonly int _take;
    private readonly bool _isCreated;

    private Page(int skip, int take)
    {
        _skip = skip;
        _take = take;
        _isCreated = true;
    }

    /// <summary>Gets how many rows the query passes over before the first it returns.</summary>
    /// <exception cref="InvalidOperationException">This is <c>default(Page)</c>.</exception>
    public int Skip => _isCreated ? _skip : throw NotAPage();

    /// <summary>Gets the most rows the query returns.</summary>
    /// <exception cref="InvalidOperationException">This is <c>default(Page)</c>.</exception>
    public int Take => _isCreated ? _take : throw NotAPage();

    /// <summary>The bounds of the page, or <c>default(Page)</c> where there is none.</summary>
    public override string ToString() =>
        _isCreated ? $"Page {{ Skip = {_skip}, Take = {_take} }}" : "default(Page)";

    /// <summary>Creates the page that passes over <paramref name="skip"/> rows and returns at most <paramref name="take"/>.</summary>
    /// <param name="skip">The rows to pass over, zero or more.</param>
    /// <param name="take">The most rows to return, zero or more, as the criteria's <c>Take</c> accepts.</param>
    /// <returns>The page.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A number is negative.</exception>
    public static Page Of(int skip, int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(skip);
        ArgumentOutOfRangeException.ThrowIfNegative(take);

        return new Page(skip, take);
    }

    private static InvalidOperationException NotAPage() =>
        new("default(Page) is not a page; create one with Page.Of(skip, take).");
}
