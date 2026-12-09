namespace AiMouseDictation.Core.Sessions;

/// <summary>
/// The first moment of a dictation. The button is pressed at one time, the microphone may really begin to hear a
/// moment later: measured on 2026-12-09 with the mode «mouse as a microphone for programs» on, the mouse sent its
/// first sound 1,0–1,4 s after the press (101 dictations of the journal; 0,01 s with the mode off). Until the sound
/// comes the pill asks to wait, and the seconds of the dictation count from the sound, not from the press: they show
/// how long the program has been hearing. Safe from any thread: the press is noted on the loop, the sound on the
/// thread of the microphone.
/// </summary>
public sealed class SoundWait
{
    /// <summary>Without a sound frame for this long after the press the user is asked to wait (the sound of a healthy
    /// start comes in some tens of milliseconds: the words are never seen).</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(250);

    private long _pressed;          // UTC ticks; 0 = no press
    private long _sound;            // UTC ticks; 0 = no sound yet

    public bool PressedOnce => Volatile.Read(ref _pressed) != 0;
    public bool SoundArrived => Volatile.Read(ref _sound) != 0;

    public void Pressed(DateTimeOffset now)
    {
        Volatile.Write(ref _sound, 0);
        Volatile.Write(ref _pressed, now.UtcTicks);
    }

    /// <summary>A sound frame came. True when it was the first one of this dictation.</summary>
    public bool Sound(DateTimeOffset now) => Interlocked.CompareExchange(ref _sound, now.UtcTicks, 0) == 0;

    /// <summary>How long after the press the sound began (zero before it did).</summary>
    public TimeSpan Latency => TimeSpan.FromTicks(Math.Max(0, Volatile.Read(ref _sound) - Volatile.Read(ref _pressed)));

    /// <summary>The button is pressed, the grace is over and not a sound frame has come: the user is asked to wait.</summary>
    public bool Waiting(DateTimeOffset now) =>
        PressedOnce && !SoundArrived && now.UtcTicks - Volatile.Read(ref _pressed) >= Grace.Ticks;

    /// <summary>Seconds of the dictation as the user sees them: from the first sound, zero before it.</summary>
    public double Elapsed(DateTimeOffset now)
    {
        var sound = Volatile.Read(ref _sound);
        return sound == 0 ? 0 : (now.UtcTicks - sound) / (double)TimeSpan.TicksPerSecond;
    }
}
