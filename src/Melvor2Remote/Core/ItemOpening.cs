namespace Melvor2Remote.Core;

/// <summary>
/// Opens many items in small batches. The game checks bank space again for every single item it opens, and each check
/// goes through everything found so far, so one call for tens of thousands of items would freeze the game.
/// </summary>
public static class ItemOpening
{
    public const int BatchSize = 250;
    public const int TimeBudgetMs = 1500;

    /// <param name="Opened">How many were opened. The rest are untouched.</param>
    /// <param name="IsBankFull">The game stopped because the contents of the next item would not fit.</param>
    public sealed record Outcome(int Opened, bool IsBankFull);

    /// <param name="open">Opens up to this many and returns how many it did, and whether the bank ran out of room.</param>
    public static Outcome Run(int quantity, Func<int, (int Opened, bool IsBankFull)> open, Func<bool> isOutOfTime)
    {
        int total = 0;
        while (total < quantity)
        {
            int batch = Math.Min(BatchSize, quantity - total);
            var (opened, isBankFull) = open(batch);
            total += opened;
            if (isBankFull) return new(total, true);
            if (opened < batch || isOutOfTime()) break;
        }
        return new(total, false);
    }
}
