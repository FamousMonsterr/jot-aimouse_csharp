namespace AiMouseDictation.Core.Mouse;

/// <summary>Standard IMA/DVI4 ADPCM decoder. Each 0xA5 frame carries its own predictor and
/// step index, so decoding state is reset per frame.</summary>
public sealed class AdpcmDecoder
{
    private static readonly int[] Step =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
        50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
        337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
        2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442,
        11487, 12635, 13899, 15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];

    private static readonly int[] Index = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

    private int _predictor;
    private int _stepIndex;

    public AdpcmDecoder(short predictor = 0, int stepIndex = 0)
    {
        Reset(predictor, stepIndex);
    }

    public void Reset(short predictor, int stepIndex)
    {
        _predictor = predictor;
        _stepIndex = Math.Clamp(stepIndex, 0, 88);
    }

    public int Predictor => _predictor;
    public int StepIndex => _stepIndex;

    private int Nibble(int code)
    {
        var step = Step[_stepIndex];
        var diff = step >> 3;
        if ((code & 4) != 0) diff += step;
        if ((code & 2) != 0) diff += step >> 1;
        if ((code & 1) != 0) diff += step >> 2;
        _predictor = Math.Clamp((code & 8) != 0 ? _predictor - diff : _predictor + diff, -32768, 32767);
        _stepIndex = Math.Clamp(_stepIndex + Index[code], 0, 88);
        return _predictor;
    }

    /// <summary>Decodes packed nibbles into <paramref name="output"/>; returns the sample count.</summary>
    public int Decode(ReadOnlySpan<byte> data, bool highNibbleFirst, Span<short> output)
    {
        var n = 0;
        foreach (var b in data)
        {
            var hi = b >> 4;
            var lo = b & 0x0F;
            output[n++] = (short)Nibble(highNibbleFirst ? hi : lo);
            if (n < output.Length)
                output[n++] = (short)Nibble(highNibbleFirst ? lo : hi);
        }
        return n;
    }

    /// <summary>Decodes one 0xA5 audio frame: [A5 len 80|seq stepIndex predictorBE.. payload..], high nibble first.</summary>
    public static int DecodeAudioFrame(ReadOnlySpan<byte> report, Span<short> output)
    {
        if (!MouseProtocol.IsAudio(report) || output.Length < (report.Length - 7) * 2)
            return 0;
        var stepIndex = report[4];
        var predictor = (short)((report[5] << 8) | report[6]);
        var dec = new AdpcmDecoder(predictor, stepIndex);
        // A >= 114-byte payload whose second half is all zero is a padded 57-byte one.
        var payload = report[7..];
        if (payload.Length >= 114 && payload[57..].IndexOfAnyExcept((byte)0) < 0)
            payload = payload[..57];
        return dec.Decode(payload, true, output);
    }
}
