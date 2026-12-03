using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Pages;
using static AiMouseDictation.Core.Localization.Text;

namespace AiMouseDictation.App.Windows;

/// <summary>The main window: a sidebar with pages, as Jot's SettingsWindow.</summary>
public partial class MainWindow : Window
{
    /// <summary>The sidebar: built for each window, so that it follows the interface language.</summary>
    private static (string Key, string Title)[] Items() =>
    [
        ("history", T("История")),
        ("dictionary", T("Словарь")),
        ("mouse", T("Мышь и кнопки")),
        ("mic4apps", T("Микрофон для программ")),
        ("dictation", T("Диктовка")),
        ("general", T("Общие")),
        ("privacy", T("Приватность")),
        ("keys", T("Ключи API и дополнительно")),
        ("about", T("О программе")),
    ];

    /// <summary>The page shown now (its key): the window reopens on it after the interface language changes.</summary>
    public string CurrentPage { get; private set; } = "history";

    private readonly AppContext _ctx;

    public MainWindow(AppContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        Title = T("Диктовка AiMouse");
        foreach (var (key, title) in Items())
            Nav.Items.Add(new ListBoxItem { Content = title, Tag = key, Padding = new Thickness(10, 8, 10, 8) });
        Nav.SelectionChanged += (_, _) =>
        {
            if (Nav.SelectedItem is ListBoxItem { Tag: string page })
                Show(page);
        };
        // The app owns OpenPageRequested for the whole lifetime of the process: it creates this window when
        // there is none and shows it when there is. Setting it to null on close made every later request
        // from the tray menu, the update balloon or a second launch disappear without a trace.
    }

    public void Show(string page)
    {
        var items = Items();
        var index = Array.FindIndex(items, i => i.Key == page);
        if (index < 0)
            index = 0;
        CurrentPage = items[index].Key;
        if (Nav.SelectedIndex != index)
        {
            Nav.SelectedIndex = index;      // raises SelectionChanged → Show again
            return;
        }
        PageHost.Content = Pages.Pages.Build(page, _ctx);
    }
}
