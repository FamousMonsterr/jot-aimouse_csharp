using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AiMouseDictation.App.Design;
using AiMouseDictation.App.Pages;

namespace AiMouseDictation.App.Windows;

/// <summary>The main window: a sidebar with pages, as Jot's SettingsWindow.</summary>
public partial class MainWindow : Window
{
    private static readonly (string Key, string Title)[] Items =
    [
        ("history", "История"),
        ("dictionary", "Словарь"),
        ("mouse", "Мышь и кнопки"),
        ("dictation", "Диктовка"),
        ("general", "Общие"),
        ("privacy", "Приватность"),
        ("keys", "Ключи API и дополнительно"),
        ("about", "О программе"),
    ];

    private readonly AppContext _ctx;

    public MainWindow(AppContext ctx)
    {
        _ctx = ctx;
        InitializeComponent();
        foreach (var (key, title) in Items)
            Nav.Items.Add(new ListBoxItem { Content = title, Tag = key, Padding = new Thickness(10, 8, 10, 8) });
        Nav.SelectionChanged += (_, _) =>
        {
            if (Nav.SelectedItem is ListBoxItem { Tag: string page })
                Show(page);
        };
        Closed += (_, _) => _ctx.OpenPageRequested = null;
    }

    public void Show(string page)
    {
        var index = Array.FindIndex(Items, i => i.Key == page);
        if (index < 0)
            index = 0;
        if (Nav.SelectedIndex != index)
        {
            Nav.SelectedIndex = index;      // raises SelectionChanged → Show again
            return;
        }
        PageHost.Content = Pages.Pages.Build(page, _ctx);
        _ctx.OpenPageRequested = p =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                Show(p);
                Show();
                Activate();
            });
        };
    }
}
