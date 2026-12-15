namespace Bateia.Core.Distribution;

/// <summary>
/// A range of NSUs (both ends included) that the authority considers delivered but that was never stored here.
/// The sequential query cannot go back to it; it has to be closed with point queries (consNSU).
/// </summary>
public sealed record NsuGap
{
    /// <summary>
    /// Gaps up to this size are closed automatically (about 28 hours of point queries). A larger one usually means that
    /// another system already queries this CNPJ, so closing it needs the user's confirmation.
    /// </summary>
    public const long AutomaticLimit = 500;

    public NsuGap(Nsu first, Nsu last)
    {
        if (first > last)
        {
            throw new ArgumentException("A gap cannot end before it starts.", nameof(last));
        }

        First = first;
        Last = last;
    }

    public Nsu First { get; }

    public Nsu Last { get; }

    public long Count => Last.Value - First.Value + 1;

    public bool NeedsConfirmation => Count > AutomaticLimit;
}
