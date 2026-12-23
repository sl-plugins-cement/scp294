namespace Qlz;

internal sealed class DrinkTimeline
{
    public float EndAt { get; private set; }
    public bool Backlash { get; private set; }

    public DrinkTimeline(float endAt) => EndAt = endAt;

    /// <summary>Keeps a due backlash waiting, so it still runs for its full duration once released.</summary>
    public bool TryHoldBacklash(float now)
    {
        if (Backlash || now < EndAt) return false;
        EndAt = now;
        return true;
    }

    public bool TryStartBacklash(float now, float duration)
    {
        if (Backlash || now < EndAt) return false;
        Backlash = true;
        EndAt += duration;
        return true;
    }

    public bool Expired(float now) => now >= EndAt;
}
