using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace AiMouseDictation.Core.Engines.Local;

/// <summary>The languages of the TinyASR pack the program installs, and which of them a dictation is in.</summary>
public static class TinyAsrLanguages
{
    /// <summary>"ru", "en" or "uk" for a code of the settings ("RU_RU"), of History or of a button; null for any other language.</summary>
    public static string? Of(string? code)
    {
        var two = (code ?? "").Split('_', '-')[0].ToLowerInvariant();
        return two is "ru" or "en" or "uk" ? two : null;
    }

    /// <summary>A button of a language («Диктовка — английский») decides alone. Otherwise it is the language of the record or of
    /// the settings, which the sound may correct; a language the pack does not have gives way to that of the interface.</summary>
    internal static LocalLanguage Choose(string? asked, string? setting, bool english) => asked is "ru" or "en"
        ? new LocalLanguage(asked, Fixed: true)
        : new LocalLanguage(Of(asked) ?? Of(setting) ?? (english ? "en" : "ru"), Fixed: false);

    /// <summary>What the sound is asked about: the expected language and the one it is most often mixed with. Not all three:
    /// with Ukrainian among the candidates three seconds of Russian were told right in 86 of 100 recordings, without it in all.</summary>
    public static string Candidates(string expected) => expected == "en" ? "en,ru" : expected + ",en";
}

/// <summary>
/// TinyASR in memory: the library of Telegram's contest winner (https://github.com/dkaraush/tinyasr), built from its source by
/// <c>tools/build-tinyasr.ps1</c>, through its C interface. It recognizes in exactly one language, so the sound is first asked
/// which of two it is (tinylid); an unsure answer leaves the expected one.
/// </summary>
internal sealed class TinyAsrModel : ILoadedModel
{
    /// <summary>Less sound than this is not asked: at one second a sure answer could already be wrong.</summary>
    public const int MinSoundForLanguage = LocalAudio.Rate * 3 / 2;
    private const int MaxSoundForLanguage = LocalAudio.Rate * 10;
    /// <summary>No answer this sure was wrong in 200 recordings of 1.5 s and more.</summary>
    private const float SureOfLanguage = 0.75f;

    private nint _models;
    private nint _languages;

    public TinyAsrModel(LocalModel model)
    {
        try
        {
            var error = new byte[512];
            var speech = model.PathOf("silero_vad.onnx");
            _models = Native.Load(model.PathOf("en-ru-uk.tzf"), speech, error, (nuint)error.Length);
            if (_models == 0)
                throw new InvalidDataException(Words(error));
            Native.SetThreads(_models, (uint)LocalRecognizer.Threads);
            var bytes = File.ReadAllBytes(model.PathOf("tinylid.bin"));
            _languages = Native.LoadLanguages(bytes, (nuint)bytes.Length);
            bytes = File.ReadAllBytes(speech);
            if (_languages == 0 || Native.SetLanguagesSpeech(_languages, bytes, (nuint)bytes.Length) != 0)
                throw new InvalidDataException("tinylid.bin");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string LanguageOf(float[] samples, LocalLanguage wanted)
    {
        var expected = TinyAsrLanguages.Of(wanted.Code) ?? "en";
        if (wanted.Fixed || samples.Length < MinSoundForLanguage)
            return expected;
        var heard = new byte[32];
        var found = Native.Detect(_languages, samples, (nuint)Math.Min(samples.Length, MaxSoundForLanguage), TinyAsrLanguages.Candidates(expected), heard, (nuint)heard.Length, out var sure);
        return found == 1 && sure >= SureOfLanguage && TinyAsrLanguages.Of(Words(heard)) is { } language ? language : expected;
    }

    public string Decode(float[] samples, string language)
    {
        var error = new byte[512];
        var file = Native.NewFile(_models, language, 0, error, (nuint)error.Length);
        if (file == 0)
            throw new InvalidOperationException(Words(error));
        try
        {
            Native.Push(file, samples, (nuint)samples.Length);
            Native.Finish(file);
            var text = new StringBuilder();
            while (Marshal.PtrToStringUTF8(Native.Next(file)) is { } words)
                Append(text, words);
            return text.ToString();
        }
        finally
        {
            Native.FreeFile(file);
        }
    }

    /// <summary>Adds the words of one piece — a JSON array of {"text", "start", "end"}; "join": written without a space.</summary>
    internal static void Append(StringBuilder text, string words)
    {
        using var doc = JsonDocument.Parse(words);
        foreach (var word in doc.RootElement.EnumerateArray())
        {
            if (text.Length > 0 && !(word.TryGetProperty("join", out var join) && join.ValueKind == JsonValueKind.True))
                text.Append(' ');
            text.Append(word.GetProperty("text").GetString());
        }
    }

    private static string Words(byte[] zeroTerminated)
    {
        var end = Array.IndexOf(zeroTerminated, (byte)0);
        return Encoding.UTF8.GetString(zeroTerminated, 0, end < 0 ? zeroTerminated.Length : end);
    }

    public void Dispose()
    {
        if (_models != 0)
            Native.Free(_models);
        if (_languages != 0)
            Native.FreeLanguages(_languages);
        _models = _languages = 0;
    }

    /// <summary>The C interface of the library (include/tinyasr.h, include/tinylid.h of its source).</summary>
    private static class Native
    {
        private const string Library = "tinyasr";

        [DllImport(Library, EntryPoint = "tinyasr_load_file")]
        public static extern nint Load([MarshalAs(UnmanagedType.LPUTF8Str)] string asr, [MarshalAs(UnmanagedType.LPUTF8Str)] string speech, byte[] error, nuint errorSize);
        [DllImport(Library, EntryPoint = "tinyasr_free")]
        public static extern void Free(nint models);
        [DllImport(Library, EntryPoint = "tinyasr_set_threads")]
        public static extern void SetThreads(nint models, uint threads);
        [DllImport(Library, EntryPoint = "tinyasr_file_new")]
        public static extern nint NewFile(nint models, [MarshalAs(UnmanagedType.LPUTF8Str)] string language, uint beam, byte[] error, nuint errorSize);
        [DllImport(Library, EntryPoint = "tinyasr_file_push")]
        public static extern void Push(nint file, float[] samples, nuint count);
        [DllImport(Library, EntryPoint = "tinyasr_file_finish")]
        public static extern void Finish(nint file);
        [DllImport(Library, EntryPoint = "tinyasr_file_next")]
        public static extern nint Next(nint file);
        [DllImport(Library, EntryPoint = "tinyasr_file_free")]
        public static extern void FreeFile(nint file);
        [DllImport(Library, EntryPoint = "tinylid_load")]
        public static extern nint LoadLanguages(byte[] model, nuint size);
        [DllImport(Library, EntryPoint = "tinylid_free")]
        public static extern void FreeLanguages(nint languages);
        [DllImport(Library, EntryPoint = "tinylid_set_vad")]
        public static extern int SetLanguagesSpeech(nint languages, byte[] speech, nuint size);
        [DllImport(Library, EntryPoint = "tinylid_detect")]
        public static extern int Detect(nint languages, float[] samples, nuint count, [MarshalAs(UnmanagedType.LPUTF8Str)] string candidates, byte[] language, nuint languageSize, out float sure);
    }
}
