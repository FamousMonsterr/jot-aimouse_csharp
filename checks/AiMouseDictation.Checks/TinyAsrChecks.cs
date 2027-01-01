using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using AiMouseDictation.Core;
using AiMouseDictation.Core.Audio;
using AiMouseDictation.Core.Engines;
using AiMouseDictation.Core.Engines.Local;
using AiMouseDictation.Core.Storage;

namespace AiMouseDictation.Checks;

/// <summary>TinyASR, the default engine of new installations since 0.1.30: who is moved to it, how its packed files are installed, that the engine
/// of before dictates until the model works, and the language of a dictation. The real model is the command «tinyasr».</summary>
public static partial class Program
{
    private static async Task TinyAsrUnitAsync()
    {
        TinyAsrMigrationUnit();
        TinyAsrLanguageUnit();
        await TinyAsrStoreAsync();
        await TinyAsrSwitchAsync();
        foreach (var folder in TempFolders)
            try { Directory.Delete(folder, true); } catch { }
    }

    private static readonly List<string> TempFolders = [];

    private static string TempFolder(string name)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"aimouse-{name}-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        TempFolders.Add(folder);
        return folder;
    }

    /// <summary>The settings as a version wrote them, read by this one.</summary>
    private static SettingsStore SettingsOf(string? json, string? folder = null)
    {
        var file = Path.Combine(folder ?? TempFolder("tinyasr-settings"), "settings.json");
        if (json is not null)
            File.WriteAllText(file, json);
        return new SettingsStore(file);
    }

    /// <summary>A start of the program in a data folder: what App does before the first line of the journal, the journal, the settings.</summary>
    private static AppSettings StartIn(string folder)
    {
        var paths = new AppPaths(folder);
        if (paths.IsUnused)
            SettingsStore.StartNew(paths.SettingsFile);
        File.AppendAllText(paths.LogFile, "==== start ====\n");
        return new SettingsStore(paths.SettingsFile).Value;
    }

    private static void TinyAsrMigrationUnit()
    {
        void C(bool ok, string what) => Check(ok, "tinyasr settings: " + what);
        (TranscriptionProvider Provider, bool Pending) Read(string json)
        {
            var value = SettingsOf(json).Value;
            return (value.Provider, value.SwitchToTinyAsr);
        }
        C((int)TranscriptionProvider.TinyAsr == 4 && (int)TranscriptionProvider.Local == 3, "the numbers the files keep: Parakeet stays 3, TinyASR is 4");
        C(Read("""{"provider":0,"micLinkLanguage":"RU_RU"}""") == (TranscriptionProvider.MicLink, false), "a user of the cloud stays on the cloud");
        C(Read("""{"micLinkLanguage":"RU_RU"}""") == (TranscriptionProvider.MicLink, false) && Read("{}") == (TranscriptionProvider.MicLink, false), "so does one whose settings name no engine");
        C(Read("""{"provider":3,"micLinkLanguage":"RU_RU"}""") == (TranscriptionProvider.Local, true), "Parakeet of before goes on working, and TinyASR is on its way");
        C(Read("""{"provider":3,"micLinkLanguage":"EN_US"}""") == (TranscriptionProvider.Local, true) && Read("""{"provider":3,"micLinkLanguage":"UK_UA"}""") == (TranscriptionProvider.Local, true),
            "Parakeet with English and Ukrainian goes the same way");
        C(Read("""{"provider":1,"micLinkLanguage":"RU_RU"}""") == (TranscriptionProvider.Deepgram, false) && Read("""{"provider":2,"micLinkLanguage":"RU_RU"}""") == (TranscriptionProvider.Gemini, false),
            "Deepgram and Gemini, chosen with a key, stay");
        C(Read("""{"provider":0,"micLinkLanguage":"DE_DE"}""") == (TranscriptionProvider.MicLink, false) && Read("""{"provider":3,"micLinkLanguage":"PL_PL"}""") == (TranscriptionProvider.Local, false),
            "a language TinyASR does not have keeps its engine");

        // A new installation and a user of the cloud without a saved engine: told apart by what is in the data folder.
        var culture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("ru-RU");
            static bool GoesToTinyAsr(AppSettings value) => value is { Provider: TranscriptionProvider.MicLink, SwitchToTinyAsr: true, TinyAsrDefaultApplied: true };
            static bool StaysOnCloud(AppSettings value) => value is { Provider: TranscriptionProvider.MicLink, SwitchToTinyAsr: false };
            var clean = Path.Combine(TempFolder("tinyasr-new"), "AiMouseDictation");
            C(GoesToTinyAsr(StartIn(clean)) && GoesToTinyAsr(StartIn(TempFolder("tinyasr-new"))), "a new installation (no data folder, or an empty one) begins with the cloud and goes to TinyASR");
            C(GoesToTinyAsr(StartIn(clean)), "its first start was broken off: the second one knows it is a new installation");
            string Used(string file, string content)
            {
                var used = TempFolder("tinyasr-used");
                File.WriteAllText(Path.Combine(used, file), content);
                return used;
            }
            var never = Used("app.log", "==== 2026-12-20 10:00:00 start ====\n");
            C(StaysOnCloud(StartIn(never)) && StaysOnCloud(StartIn(never)), "a user of the cloud who never changed a setting — a journal and no settings — stays, at every start");
            C(StaysOnCloud(StartIn(Used("settings.json", "{ not json"))) && StaysOnCloud(StartIn(Used("settings.json.tmp", "{}"))), "settings that cannot be read, or that a crash left half-written, are not a new installation");
            CultureInfo.CurrentUICulture = new CultureInfo("de-DE");
            C(StartIn(Path.Combine(TempFolder("tinyasr-new"), "AiMouseDictation")) is { Provider: TranscriptionProvider.MicLink, SwitchToTinyAsr: false, MicLinkLanguage: "DE_DE" }, "a new installation in German, which TinyASR does not have, is on the cloud");
        }
        finally { CultureInfo.CurrentUICulture = culture; }

        var folder = TempFolder("tinyasr-settings");
        var store = SettingsOf("""{"provider":3,"micLinkLanguage":"RU_RU"}""", folder);
        store.Update(s => s.SwitchToTinyAsr = false);
        var again = SettingsOf(null, folder).Value;
        C(again is { Provider: TranscriptionProvider.Local, SwitchToTinyAsr: false, TinyAsrDefaultApplied: true }, "done once: who went back to Parakeet is not moved a second time");
        store.Update(s => s.SwitchToTinyAsr = true);
        C(SettingsOf(null, folder).Value.SwitchToTinyAsr, "a switch that was not finished is remembered by the next start");
    }

    private static void TinyAsrLanguageUnit()
    {
        void C(bool ok, string what) => Check(ok, "tinyasr language: " + what);
        C(TinyAsrLanguages.Of("RU_RU") == "ru" && TinyAsrLanguages.Of("en-US") == "en" && TinyAsrLanguages.Of("UK_UA") == "uk" && TinyAsrLanguages.Of("DE_DE") is null
          && TinyAsrLanguages.Of("auto") is null && TinyAsrLanguages.Of(null) is null, "the codes of the settings, of History and of the buttons");
        C(TinyAsrLanguages.Choose("en", "RU_RU", false) == new LocalLanguage("en", true), "the button «Dictation — English» decides alone");
        C(TinyAsrLanguages.Choose(null, "RU_RU", true) == new LocalLanguage("ru", false), "the language of the settings is expected, the sound may correct it");
        C(TinyAsrLanguages.Choose("EN_US", "RU_RU", false) == new LocalLanguage("en", false) && TinyAsrLanguages.Choose("auto", "RU_RU", true) == new LocalLanguage("ru", false),
            "a record of History: its own language is expected, «auto» gives way to the settings");
        C(TinyAsrLanguages.Choose(null, "DE_DE", true).Code == "en" && TinyAsrLanguages.Choose(null, "DE_DE", false).Code == "ru", "a language it does not have gives way to that of the interface");
        C(TinyAsrLanguages.Candidates("ru") == "ru,en" && TinyAsrLanguages.Candidates("en") == "en,ru" && TinyAsrLanguages.Candidates("uk") == "uk,en", "two languages are asked about, never all three");
        var text = new StringBuilder();
        TinyAsrModel.Append(text, """[{"text":"Привет,","start":0.1,"end":0.5},{"text":"мир","start":0.5,"end":0.9}]""");
        TinyAsrModel.Append(text, """[{"text":"!","start":0.9,"end":1.0,"join":true},{"text":"Да.","start":1.2,"end":1.5}]""");
        TinyAsrModel.Append(text, "[]");
        C(text.ToString() == "Привет, мир! Да.", $"the words of the library become one text («{text}»)");
    }

    private static byte[] Gzip(byte[] bytes)
    {
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Fastest, leaveOpen: true))
            gzip.Write(bytes);
        return packed.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>A model of two packed files as the hub gives TinyASR, small, with what the server has to give for it.</summary>
    private static (LocalModelInfo Info, Dictionary<string, byte[]> Packed, Dictionary<string, byte[]> Plain) SmallTinyAsr()
    {
        var random = new Random(20270101);
        var plain = new Dictionary<string, byte[]> { ["speech.bin"] = new byte[40_000], ["words.bin"] = new byte[3_000_000] };
        foreach (var bytes in plain.Values)
            random.NextBytes(bytes);
        var packed = plain.ToDictionary(pair => pair.Key + ".gz", pair => Gzip(pair.Value));
        var files = plain.Select(pair => new LocalModelFile(pair.Key, packed[pair.Key + ".gz"].Length, Sha(packed[pair.Key + ".gz"]), "Small", "rev1")
        {
            Owner = "somebody", Source = $"models/{pair.Key}.gz", Unpacked = new LocalModelContent(pair.Value.Length, Sha(pair.Value)),
        }).ToArray();
        return (new LocalModelInfo("small-tiny", "somebody", "Apache-2.0", "http://localhost/", files), packed, plain);
    }

    private static async Task TinyAsrStoreAsync()
    {
        void C(bool ok, string what) => Check(ok, "tinyasr store: " + what);
        var (info, packed, plain) = SmallTinyAsr();
        var port = FreeTcpPort();
        using var server = new ModelServer(packed, port);
        var host = $"http://localhost:{port}/";
        var root = TempFolder("tinyasr-store");
        LocalModel Make(LocalModelInfo of, string name) => new(new AppPaths(Path.Combine(root, name)), hosts: [host], retryPause: TimeSpan.FromMilliseconds(20), info: of);
        var ct = CancellationToken.None;

        C(LocalModel.UrlOf(LocalModelInfo.TinyAsr.Files[2], "https://huggingface.co/") ==
          "https://huggingface.co/TelegramMessenger/TinyASR/resolve/688bb321efd4609a4ff1378647faba0a6ce4e48e/models/en-ru-uk.tzf.gz", "the address of the real pack");
        C(LocalModelInfo.TinyAsr.Files.Sum(file => file.Size) == 39_215_792 && LocalModelInfo.TinyAsr.Files.Sum(file => file.DiskSize) == 44_904_906, "the size of the real model: 39 MB to download, 45 MB on the disk");

        server.CutShort["words.bin.gz"] = 1;
        var model = Make(info, "plain");
        await model.DownloadAsync(ct);
        C(model.IsReady && plain.All(pair => File.ReadAllBytes(model.PathOf(pair.Key)).SequenceEqual(pair.Value)), $"a packed file, cut short on the way, comes whole and is unpacked byte for byte ({model.State} {model.Error})");
        C(server.Asked.Contains("words.bin.gz from 1500000") && model.Progress == 1, $"the rest was asked for, not the whole again ({string.Join("; ", server.Asked)})");
        C(Directory.GetFiles(model.Folder).Select(Path.GetFileName).Order().SequenceEqual(["speech.bin", "verified.json", "words.bin"]), "nothing packed or half-made is left in the folder");
        var second = Make(info, "plain");
        second.Refresh();
        C(second.IsReady, "the next start finds it ready");
        File.WriteAllBytes(model.PathOf("words.bin"), new byte[100]);
        second.Refresh();
        C(!second.IsReady && second.Progress < 0.5, $"a file that is not whole any more is not a model ({second.Progress:P0})");
        server.Asked.Clear();
        await second.DownloadAsync(ct);
        C(second.IsReady && server.Asked.SequenceEqual(["words.bin.gz"]), $"and only that file comes again ({string.Join("; ", server.Asked)})");

        // The packed file is the one named, but what is in it is not (a mistake in the pins): never taken.
        var wrong = info with { Files = [info.Files[0], info.Files[1] with { Unpacked = new LocalModelContent(plain["words.bin"].Length, new string('0', 64)) }] };
        var refused = Make(wrong, "wrong");
        await refused.DownloadAsync(ct);
        C(refused.State == LocalModelState.Failed && !File.Exists(refused.PathOf("words.bin")) && !File.Exists(refused.PathOf("words.bin") + ".new"), "other contents than the named ones are not taken");
        var bomb = info with { Files = [info.Files[1] with { Unpacked = new LocalModelContent(1000, Sha(plain["words.bin"])) }] };
        var tooBig = Make(bomb, "bomb");
        await tooBig.DownloadAsync(ct);
        C(tooBig.State == LocalModelState.Failed && !File.Exists(tooBig.PathOf("words.bin")), "a file that unpacks into more than it should is stopped");
    }

    /// <summary>A model in memory that is no model: it answers with the language it was asked in.</summary>
    private sealed class PretendModel : ILoadedModel
    {
        public string LanguageOf(float[] samples, LocalLanguage wanted) => wanted.Code;
        public string Decode(float[] samples, string language) => "words in " + language;
        public void Dispose() { }
    }

    private static async Task<bool> Until(Func<bool> condition, int seconds = 10)
    {
        for (var clock = Stopwatch.StartNew(); clock.Elapsed.TotalSeconds < seconds; await Task.Delay(10))
            if (condition())
                return true;
        return condition();
    }

    private static async Task TinyAsrSwitchAsync()
    {
        void C(bool ok, string what) => Check(ok, "tinyasr switch: " + what);
        var (info, packed, _) = SmallTinyAsr();
        var port = FreeTcpPort();
        using var server = new ModelServer(packed, port);
        var root = TempFolder("tinyasr-switch");
        var count = 0;
        (SettingsStore Settings, LocalService Service, TinyAsrSwitch Switch, List<string> Told) Make(string json, string? host = null, Func<LocalModel, ILoadedModel>? load = null, int retryMs = 60_000, string? folder = null)
        {
            folder ??= Path.Combine(root, "copy-" + count++);
            Directory.CreateDirectory(folder);
            var settings = SettingsOf(File.Exists(Path.Combine(folder, "settings.json")) ? null : json, folder);
            var model = new LocalModel(new AppPaths(folder), hosts: [host ?? $"http://localhost:{port}/"], retryPause: TimeSpan.FromMilliseconds(5), info: info);
            var service = new LocalService(model, load ?? (_ => new PretendModel()), session => TinyAsrLanguages.Choose(session.Override, settings.Read(s => s.MicLinkLanguage), false));
            var way = new TinyAsrSwitch(settings, service, TimeSpan.FromMilliseconds(retryMs));
            var told = new List<string>();
            way.Switched += () => { lock (told) told.Add("switched"); };
            model.Refresh();
            return (settings, service, way, told);
        }
        TranscriptionProvider Engine(SettingsStore settings) => settings.Read(s => s.Provider);
        // Failures are counted as they are told: the next attempt may begin before a look at the state would see one.
        Func<int> FailuresOf(LocalService of)
        {
            var failures = 0;
            of.Model.Changed += () => { if (of.Model.State == LocalModelState.Failed) Interlocked.Increment(ref failures); };
            return () => Volatile.Read(ref failures);
        }
        const string Parakeet = """{"provider":3,"micLinkLanguage":"RU_RU"}""";
        // A new installation: the cloud dictates until TinyASR can.
        const string Cloud = """{"provider":0,"micLinkLanguage":"RU_RU","switchToTinyAsr":true,"tinyAsrDefaultApplied":true}""";

        // The ordinary way: an update of a copy that dictated with Parakeet.
        server.Slow["words.bin.gz"] = 15;
        var loadedWhile = (TranscriptionProvider)(-1);
        SettingsStore? first = null;
        var (settings, service, way, told) = Make(Parakeet, load: _ => { loadedWhile = Engine(first!); return new PretendModel(); });
        first = settings;
        way.Start();
        C(await Until(() => service.Model.IsDownloading) && Engine(settings) == TranscriptionProvider.Local && way.Pending, "the download begins by itself, Parakeet goes on dictating");
        C(await Until(() => Engine(settings) == TranscriptionProvider.TinyAsr) && !way.Pending && service.Model.IsReady, "the files are in place — TinyASR dictates");
        C(loadedWhile == TranscriptionProvider.Local && service.InMemory, "the model was loaded before the engine changed, not after");
        C(await Until(() => told.Count == 1) && SettingsOf(null, Path.Combine(root, "copy-0")).Value is { Provider: TranscriptionProvider.TinyAsr, SwitchToTinyAsr: false }, "it is said once and kept in the file");
        var wav = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", "ru.wav"));
        C((await service.TranscribeAsync(wav, 5, SessionLanguage.Default, [], CancellationToken.None)).Text == "words in ru"
          && (await service.TranscribeAsync(wav, 5, new SessionLanguage("en"), [], CancellationToken.None)) is { Text: "words in en", ModelId: "small-tiny/auto" }, "a dictation goes to it in the language of the settings or of the button");
        way.Choose(TranscriptionProvider.Local);
        C(Engine(settings) == TranscriptionProvider.Local && !way.Pending, "Parakeet can be chosen again at once");
        way.Choose(TranscriptionProvider.TinyAsr);
        C(await Until(() => Engine(settings) == TranscriptionProvider.TinyAsr), "and TinyASR again, without a download");
        way.Dispose();
        server.Slow.Clear();

        // No network: the engine of before stays for as long as it takes, and the next start goes on.
        // Windows tries a refused address for two seconds before it says so, and a download makes six attempts.
        var offline = Make(Cloud, host: $"http://127.0.0.1:{FreeTcpPort()}/", retryMs: 50);
        var failures = FailuresOf(offline.Service);
        offline.Switch.Start();
        C(await Until(() => failures() >= 1, 60) && Engine(offline.Settings) == TranscriptionProvider.MicLink && offline.Switch.Pending, "offline: the download fails, the cloud goes on dictating, the switch waits");
        C(await Until(() => failures() >= 2, 60) && Engine(offline.Settings) == TranscriptionProvider.MicLink && offline.Switch.Pending, "offline: it is tried again by itself");
        offline.Switch.Dispose();

        // The network comes back: the next attempt succeeds.
        server.Refuse["speech.bin.gz"] = 6;
        var back = Make(Cloud, retryMs: 100);
        var refusals = FailuresOf(back.Service);
        var engineAtFailure = (TranscriptionProvider)(-1);
        back.Service.Model.Changed += () => { if (back.Service.Model.State == LocalModelState.Failed) engineAtFailure = Engine(back.Settings); };
        back.Switch.Start();
        C(await Until(() => refusals() >= 1) && await Until(() => engineAtFailure == TranscriptionProvider.MicLink), "a server that refuses: the cloud stays");
        C(await Until(() => Engine(back.Settings) == TranscriptionProvider.TinyAsr), "a later attempt succeeds and the engine changes without a press");
        back.Switch.Dispose();

        // A start in the middle of the way: what came is kept.
        server.Slow["words.bin.gz"] = 40;
        var folder = Path.Combine(root, "half");
        var half = Make(Parakeet, folder: folder);
        half.Switch.Start();
        await Until(() => half.Service.Model.Progress > 0.2);
        half.Switch.Dispose();
        half.Service.Model.Stop();
        await Until(() => !half.Service.Model.IsDownloading);
        half.Settings.Save();
        server.Slow.Clear();
        server.Asked.Clear();
        var resumed = Make(Parakeet, folder: folder);
        C(resumed.Switch.Pending && Engine(resumed.Settings) == TranscriptionProvider.Local, "closed in the middle: the next start still knows where it was going");
        resumed.Switch.Start();
        C(await Until(() => Engine(resumed.Settings) == TranscriptionProvider.TinyAsr) && server.Asked.Any(name => name.StartsWith("words.bin.gz from ")), $"and goes on from the same place ({string.Join("; ", server.Asked)})");
        resumed.Switch.Dispose();

        // Whole files that do not work (the library is missing, the processor is too old): the engine of before stays.
        var loads = 0;
        var broken = Make(Parakeet, load: _ => { Interlocked.Increment(ref loads); throw new DllNotFoundException("tinyasr"); }, retryMs: 30);
        broken.Switch.Start();
        C(await Until(() => broken.Switch.LoadError is not null) && Engine(broken.Settings) == TranscriptionProvider.Local, $"a model that does not load: Parakeet stays ({broken.Switch.LoadError})");
        await Task.Delay(200);
        C(loads == 1 && broken.Told.Count == 0, $"it is not loaded over and over ({loads})");
        broken.Switch.Dispose();

        // The user decides otherwise in the middle.
        server.Slow["words.bin.gz"] = 40;
        var changed = Make(Cloud);
        changed.Switch.Start();
        await Until(() => changed.Service.Model.IsDownloading);
        changed.Switch.Choose(TranscriptionProvider.Deepgram);
        C(Engine(changed.Settings) == TranscriptionProvider.Deepgram && !changed.Switch.Pending && await Until(() => !changed.Service.Model.IsDownloading), "another engine chosen on the way: it works at once, the download ends");
        changed.Switch.Dispose();
        var stopped = Make(Cloud, retryMs: 30);
        stopped.Switch.Start();
        await Until(() => stopped.Service.Model.IsDownloading);
        stopped.Switch.Stop();
        await Until(() => !stopped.Service.Model.IsDownloading);
        await Task.Delay(200);
        C(Engine(stopped.Settings) == TranscriptionProvider.MicLink && !stopped.Switch.Pending && !stopped.Service.Model.IsDownloading, "the button «Stop»: nothing begins again by itself");
        server.Slow.Clear();
        stopped.Switch.Choose(TranscriptionProvider.TinyAsr);
        C(await Until(() => Engine(stopped.Settings) == TranscriptionProvider.TinyAsr), "chosen in the list after that, it is installed and comes on");
        stopped.Switch.Dispose();

        server.Slow["words.bin.gz"] = 15;
        var german = Make(Cloud);
        german.Switch.Start();
        german.Settings.Update(s => s.MicLinkLanguage = "DE_DE");
        C(await Until(() => !german.Switch.Pending) && Engine(german.Settings) == TranscriptionProvider.MicLink && german.Service.Model.IsReady, "the language became German on the way: the cloud, which knows it, stays");
        german.Switch.Dispose();
        server.Slow.Clear();

        // Nobody asked for it: nothing is downloaded.
        foreach (var (json, engine, who) in new[]
        {
            ("""{"provider":1,"micLinkLanguage":"RU_RU"}""", TranscriptionProvider.Deepgram, "a user of Deepgram"),
            ("""{"provider":2,"micLinkLanguage":"RU_RU"}""", TranscriptionProvider.Gemini, "a user of Gemini"),
            ("""{"provider":0,"micLinkLanguage":"RU_RU"}""", TranscriptionProvider.MicLink, "a user of the cloud from before the update"),
            ("""{"micLinkLanguage":"RU_RU"}""", TranscriptionProvider.MicLink, "a user of the cloud whose settings name no engine"),
        })
        {
            server.Asked.Clear();
            var stays = Make(json, retryMs: 20);
            stays.Switch.Start();
            await Task.Delay(150);
            C(server.Asked.Count == 0 && Engine(stays.Settings) == engine && !stays.Switch.Pending && !Directory.Exists(stays.Service.Model.Folder), who + " downloads nothing and stays");
            if (engine == TranscriptionProvider.MicLink)
            {
                stays.Switch.Choose(TranscriptionProvider.TinyAsr);
                C(await Until(() => Engine(stays.Settings) == TranscriptionProvider.TinyAsr), who + " can choose TinyASR: it is installed and comes on");
            }
            stays.Switch.Dispose();
        }
    }

    /// <summary>
    /// TinyASR with its real model, as a new installation meets it: a copy that begins with the cloud, in a folder with
    /// Cyrillic letters, downloads the model from the hub and comes to TinyASR by itself; then two recordings (Russian and English),
    /// and the sounds a library can stumble over. Needs the library (tools/build-tinyasr.ps1) and the net; no mouse, no insertion.
    /// </summary>
    private static async Task<int> TinyAsrAsync(string? folder)
    {
        folder ??= Path.Combine(TempFolder("tinyasr"), "Данные диктовки");
        Directory.CreateDirectory(folder);
        void C(bool ok, string what) => Check(ok, "tinyasr real: " + what);
        AppLog.Init(Path.Combine(folder, "app.log"));
        var settings = SettingsOf("""{"provider":0,"micLinkLanguage":"RU_RU","switchToTinyAsr":true,"tinyAsrDefaultApplied":true}""", folder);
        var engines = new EngineFactory(settings, new AppPaths(folder));
        var service = engines.TinyAsr;
        service.Model.Refresh();
        var clock = Stopwatch.StartNew();
        engines.Switch.Start();
        C(await Until(() => settings.Read(s => s.Provider) == TranscriptionProvider.TinyAsr || engines.Switch.LoadError is not null, 300) && engines.Switch.LoadError is null
          && engines.Create() == service, $"from the cloud to TinyASR by itself in {clock.Elapsed.TotalSeconds:0.0} s ({service.Model.State} {service.Model.Error}{engines.Switch.LoadError})");
        if (!service.Model.IsReady || engines.Switch.LoadError is not null)
            return 1;

        byte[] Sample(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "samples", name + ".wav"));
        const string Russian = "парижане слывут эгоцентричными грубыми и надменными", English = "television reports show white smoke coming from the plant";
        static string Plain(string text) => new([.. text.ToLowerInvariant().Where(c => char.IsLetter(c) || c == ' ')]);
        async Task Say(byte[] wav, string? language, string expected, string what)
        {
            var watch = Stopwatch.StartNew();
            var result = await service.TranscribeAsync(wav, 5, new SessionLanguage(language), [], CancellationToken.None);
            C(Plain(result.Text) == expected && result.ModelId == LocalService.TinyAsrId, $"{what}: «{result.Text}» in {watch.Elapsed.TotalMilliseconds:0} ms");
        }
        await Say(Sample("ru"), null, Russian, "Russian with Russian in the settings");
        await Say(Sample("en"), null, English, "English with Russian in the settings — the sound says so");
        await Say(Sample("ru"), "ru", Russian, "the button of Russian");
        settings.Update(s => s.MicLinkLanguage = "EN_US");
        await Say(Sample("ru"), null, Russian, "Russian with English in the settings");

        var live = service.CreateLive(SessionLanguage.Default, [])!;
        var guesses = 0;
        live.Partial += _ => Interlocked.Increment(ref guesses);
        await live.BeginAsync(CancellationToken.None);
        var pcm = WavReader.Read(Path.Combine(AppContext.BaseDirectory, "samples", "en.wav")).Pcm16k;
        await FeedRealTimeAsync(live, pcm, CancellationToken.None);
        var final = await live.FinishAsync(TimeoutPolicy.LiveFinal, pcm.Length / 2, CancellationToken.None);
        await live.DisposeAsync();
        C(Plain(final?.Text ?? "") == English && guesses > 0, $"a live dictation: {guesses} guesses on the pill, then «{final?.Text}»");

        // Sounds without words, of many lengths: the library must live through all of them (a failure inside it ends the process).
        var random = new Random(1);
        var tried = 0;
        foreach (var samples in new[] { 0, 1, 159, 160, 400, 1600, 3200, 8000, 16000, 24000, 48000, 16000 * 31 })
            foreach (var loudness in new[] { 0, 300, 32767 })
                foreach (var language in new[] { null, "ru", "en" })
                {
                    var noise = new byte[samples * 2];
                    for (var i = 0; i < samples; i++)
                        BitConverter.TryWriteBytes(noise.AsSpan(i * 2), (short)(loudness == 0 ? 0 : random.Next(-loudness, loudness)));
                    await service.TranscribeAsync(WavOf(noise), samples / 16000.0, new SessionLanguage(language), [], CancellationToken.None);
                    tried++;
                }
        C(true, $"{tried} sounds without words, from nothing to 31 s: the library lives");
        var many = new List<byte>();
        for (var i = 0; i < 24; i++)
            many.AddRange(pcm);
        var longClock = Stopwatch.StartNew();
        var longText = (await service.TranscribeAsync(WavOf([.. many]), many.Count / 32000.0, SessionLanguage.Default, [], CancellationToken.None)).Text;
        C(Plain(longText).Split("smoke").Length == 25, $"{many.Count / 32000.0:0} s in one dictation: {Plain(longText).Split("smoke").Length - 1} of 24 repetitions, {longClock.Elapsed.TotalSeconds:0.0} s");
        Console.WriteLine($"     memory of the process now: {Process.GetCurrentProcess().WorkingSet64 / 1048576} MB");
        Console.WriteLine($"tinyasr: {_passed} passed, {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    private static byte[] WavOf(byte[] pcm)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        writer.Write("RIFF"u8); writer.Write(36 + pcm.Length); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(16000); writer.Write(32000); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(pcm.Length); writer.Write(pcm);
        return stream.ToArray();
    }
}
