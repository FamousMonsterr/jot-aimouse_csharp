namespace AiMouseDictation.Core.Engines.Local;

/// <summary>
/// The sound of one dictation as it comes from the microphone, for the recognizer that reads it again and again while the
/// user speaks. The sound is added on the dictation loop and taken by a worker of the guess; nothing waits on anything.
/// </summary>
internal sealed class LocalPcmBuffer
{
    public const int Rate = LocalAudio.Rate;

    /// <summary>A new guess begins only when this much sound came since the previous one began (and that one is over).</summary>
    public const int MinNewBytes = Rate * 2;

    /// <summary>
    /// How much of the end of a long dictation a guess is made of. The whole dictation is recognized once at the end; a
    /// guess of everything said so far takes longer and longer (one of 100 s is decoded for ten seconds: on a recording of
    /// 157 s the pill stood still for twelve seconds between guesses, and the end waited for the running one), and the
    /// pill shows the last words anyway.
    /// </summary>
    public const int GuessSeconds = 30;

    private readonly object _gate = new();
    private byte[] _bytes = new byte[Rate * 2 * 8];    // eight seconds to begin with
    private int _count;                                 // bytes of sound so far
    private int _guessed;                               // how many bytes there were when the last guess began
    private bool _busy;                                 // the guess is being decoded

    /// <summary>Everything the microphone gave, in bytes.</summary>
    public long AcceptedBytes { get; private set; }

    /// <summary>Sound so far, in samples.</summary>
    public int Samples
    {
        get { lock (_gate) return _count / 2; }
    }

    public void Add(ReadOnlySpan<byte> pcm16Le)
    {
        if (pcm16Le.IsEmpty)
            return;
        lock (_gate)
        {
            if (_count + pcm16Le.Length > _bytes.Length)
                Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, _count + pcm16Le.Length));
            pcm16Le.CopyTo(_bytes.AsSpan(_count));
            _count += pcm16Le.Length;
            AcceptedBytes += pcm16Le.Length;
        }
    }

    /// <summary>
    /// The sound for the next guess — the whole dictation, or only its last <see cref="GuessSeconds"/> when it is longer
    /// — or null: the previous guess is not over yet, or too little new sound came since it began. The guess must be
    /// ended with <see cref="GuessDone"/>.
    /// </summary>
    public float[]? TakeGuess()
    {
        byte[] copy;
        lock (_gate)
        {
            if (_busy || _count - _guessed < MinNewBytes)
                return null;
            _busy = true;
            _guessed = _count;
            var start = Math.Max(0, _count - GuessSeconds * Rate * 2);
            start -= start & 1;                          // a whole number of samples
            copy = new byte[_count - start];
            Array.Copy(_bytes, start, copy, 0, copy.Length);
        }
        return WithPause(BytesToSamples(copy));
    }

    public void GuessDone()
    {
        lock (_gate) _busy = false;
    }

    /// <summary>All the sound there is now.</summary>
    public float[] TakeAll()
    {
        byte[] copy;
        lock (_gate)
        {
            copy = new byte[_count - (_count & 1)];
            Array.Copy(_bytes, copy, copy.Length);
        }
        return WithPause(BytesToSamples(copy));
    }

    /// <summary>The sound with the pause in front, as every recognition gets it; nothing stays nothing.</summary>
    private static float[] WithPause(short[] samples) => samples.Length == 0 ? [] : LocalAudio.Lead(LocalAudio.ToFloat(samples));

    private static short[] BytesToSamples(byte[] bytes)
    {
        var samples = new short[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = (short)(bytes[2 * i] | (bytes[2 * i + 1] << 8));
        return samples;
    }
}
