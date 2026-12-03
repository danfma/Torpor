namespace Torpor.Spikes.Ordering;

public sealed class Attachment<TContent>
{
    private TContent _content;

    public Attachment(TContent content) => _content = content;

    private Attachment() => _content = default!;

    public TContent Content => _content;
}
