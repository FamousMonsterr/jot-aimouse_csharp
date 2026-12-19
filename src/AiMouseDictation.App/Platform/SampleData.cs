using AiMouseDictation.App.QuickMenu;
using AiMouseDictation.Core.History;
using AiMouseDictation.Core.Storage;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Platform;

/// <summary>Sample dictations for the README screenshots and the demos, in the language of the interface: English
/// speech in the English pictures, Russian speech in the Russian ones. None of it is the user's own text.</summary>
public static class SampleData
{
    private static QuickMenuEntry Entry(string text, string hint) => new(text, text, hint);

    /// <summary>The cells of the quick menu in the pictures and the demo: what the real menu shows when everything
    /// is in its usual state (nothing runs when they are clicked).</summary>
    public static List<QuickTile> QuickTiles() =>
    [
        new(T("Мышь-микрофон"), T("вкл."), () => { }, Emphasized: true),
        new(T("Диктовка без рук"), "", () => { }),
        new(T("Вставить фразу"), "", () => { }),
        new(T("История"), "", () => { }),
        new(T("Язык"), "→ " + T("Английский"), () => { }),
        new(T("Откуда звук"), T("мышь"), () => { }),
        new(T("Настройки"), "", () => { }),
        new(T("Своя команда"), T("назначить"), () => { }),
    ];

    /// <summary>Commands for the picture of the page «Mouse & buttons» (`--buttons-sample`): one of every kind. They are
    /// never run: the copy of a screenshot session has no buttons to run them from, and it ends after the picture.</summary>
    public static List<QuickCommand> Commands() =>
    [
        new() { Kind = QuickCommandKind.Text, Label = T("Подпись"), Value = T("С уважением,") + Environment.NewLine + T("Иван Петров") },
        new() { Kind = QuickCommandKind.Keys, Label = T("Выключить звук"), Value = "mute" },
        new() { Kind = QuickCommandKind.Open, Label = T("Блокнот"), Value = "notepad" },
        new() { Kind = QuickCommandKind.Macro, Label = T("Печать"), Value = "ctrl+p" + Environment.NewLine + "sleep 400" + Environment.NewLine + "enter" },
    ];

    /// <summary>What the pill shows while the user is still speaking, and once the phrase is complete.</summary>
    public static string Draft() => T("давай созвонимся в час… нет, лучше в два часа, и напомни ему про отчёт по проекту");
    public static string Final() => T("давай созвонимся в два часа и напомни ему про отчёт по проекту");

    /// <summary>The lines of the quick menu (`--demo-quickmenu`).</summary>
    public static List<QuickMenuEntry> QuickMenu() =>
    [
        Entry(T("Во-первых, нарисованное сообщение почему-то не попало в строку"), T("только что") + " · ZCode"),
        Entry(T("Давай добавим функцию открыть красиво, там, где история запросов"), T("{0} мин", 3) + " · ZCode"),
        Entry(T("Создай на основе этого репозиторий в гитхабе. Сделай его, как форк изначального Jot"), T("вчера {0}", "17:45") + " · msedge"),
        Entry(T("Проверь, пожалуйста, журнал"), T("вчера {0}", "16:20") + " · Notepad"),
    ];

    /// <summary>A short history for the History page: five dictations of the last day and a bit.</summary>
    public static IEnumerable<SessionMeta> History()
    {
        var now = DateTimeOffset.Now.AddMinutes(-1);
        yield return Row(T("Давай созвонимся в два часа вместо часа и напомни ему про отчёт по проекту"), "Code", now.AddMinutes(-3), 12.4, SessionStatus.Inserted);
        yield return Row(T("Добавь страницу настроек, где язык можно поменять без перезапуска"), "Code", now.AddMinutes(-4), 9.1, SessionStatus.Inserted);
        yield return Row(T("Во-первых, нарисованное сообщение почему-то не попало в строку"), "Slack", now.AddMinutes(-38), 6.3, SessionStatus.CopiedToClipboard);
        yield return Row(T("Проверь, пожалуйста, журнал"), "Notepad", now.AddHours(-3), 2.8, SessionStatus.Failed,
            T("Нет связи с облаком распознавания — сохранено в истории"));
        yield return Row(T("Создай на основе этого репозиторий в гитхабе. Сделай его, как форк изначального Jot"), "msedge", now.AddHours(-26), 11.7, SessionStatus.Inserted);
    }

    private static SessionMeta Row(string text, string app, DateTimeOffset at, double seconds, SessionStatus status, string? error = null)
    {
        var language = IsEnglish ? "EN_US" : "RU_RU";
        return new SessionMeta
        {
            StartedAt = at,
            TargetAppId = app,
            TargetAppName = app,
            AudioDurationSeconds = seconds,
            RawTranscript = text,
            CleanedTranscript = text,
            Status = status,
            Language = language,
            ModelId = "miclink/model-61/" + language,
            PipelineSeconds = 1.2,
            ErrorCode = error is null ? null : "Network",
            ErrorMessage = error,
        };
    }
}
