using System;
using System.Collections.Generic;
using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing.RowVersions;

/// <summary>
/// An entity whose version is the database's row version (<c>xmin</c>, ADR-0016), mapped by field.
/// Its table has no version column.
/// </summary>
public sealed class Board
{
    private uint _rowVersion;

    // Replaced by a persistent bag when attached to a session.
#pragma warning disable CA1859
    private IList<Card> _cards = new List<Card>();
#pragma warning restore CA1859

    private Board() { }

    public Board(Guid id, string title)
    {
        Id = id;
        Title = title;
    }

    public Guid Id { get; private set; }

    public string Title { get; private set; } = "";

    public uint RowVersion => _rowVersion;

    public IEnumerable<Card> Cards => _cards;

    public void Rename(string title) => Title = title;

    /// <summary>Alters the identifier after the instance was tracked, which the session refuses to write.</summary>
    public void ChangeIdTo(Guid id) => Id = id;

    public void Add(Card card)
    {
        _cards.Add(card);
        card.PlaceOn(this);
    }

    public void Remove(Card card) => _cards.Remove(card);
}

/// <summary>A child of a <see cref="Board"/> whose row version is mapped through its property.</summary>
public sealed class Card
{
    private LazyRef<Board, Guid> _board;

    private Card() { }

    public Card(Guid id, string title)
    {
        Id = id;
        Title = title;
    }

    public Guid Id { get; private set; }

    public string Title { get; private set; } = "";

    public uint RowVersion { get; private set; }

    public Board Board => _board.Value!;

    public void Retitle(string title) => Title = title;

    public void PlaceOn(Board board) => _board.Set(board, board.Id);
}
