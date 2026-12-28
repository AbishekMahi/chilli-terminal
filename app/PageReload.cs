using System.Collections.Generic;

// When the process that draws the page ends, the page is loaded again, but not for ever: a page that ends again and again
// would reload without end.
sealed class ReloadLimit
{
    const int Most = 3;
    const long WithinMs = 60000;
    readonly Queue<long> times = new Queue<long>();

    public bool Allow(long nowMs)
    {
        while (times.Count > 0 && nowMs - times.Peek() >= WithinMs)
            times.Dequeue();
        if (times.Count >= Most)
            return false;
        times.Enqueue(nowMs);
        return true;
    }
}
