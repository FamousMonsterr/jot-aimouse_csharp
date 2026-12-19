using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AiMouseDictation.App.Design;

/// <summary>Small helpers that build Jot-styled controls in code, so pages stay short.</summary>
public static class Ui
{
    private static Brush Res(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Transparent;

    private static T Ref<T>(T control, DependencyProperty property, string key) where T : Control
    {
        control.SetResourceReference(property, key);
        return control;
    }

    public static TextBlock Text(string text, double size = JotUI.Body, FontWeight? weight = null, bool wrap = false)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurface");
        return block;
    }

    public static TextBlock Title(string text) => Text(text, JotUI.Headline);

    public static TextBlock Subtitle(string text)
    {
        var block = Text(text, JotUI.Body, wrap: true);
        block.SetResourceReference(TextBlock.ForegroundProperty, "Brush.OnSurfaceVariant");
        return block;
    }

    /// <summary>A titled card with a body.</summary>
    public static Border Card(string? title, params UIElement[] content)
    {
        var panel = new StackPanel();
        if (title is not null)
        {
            var heading = Text(title, JotUI.Title, FontWeights.Medium);
            heading.Margin = new Thickness(0, 0, 0, JotUI.Xs);
            panel.Children.Add(heading);
        }
        foreach (var child in content)
        {
            if (child is FrameworkElement { Margin: { } m } fe && m == new Thickness(0))
                fe.Margin = new Thickness(0, JotUI.Xxs, 0, JotUI.Xxs);
            panel.Children.Add(child);
        }
        var card = new Border
        {
            Child = panel,
            CornerRadius = new CornerRadius(JotUI.RadiusLarge),
            Padding = new Thickness(JotUI.L, JotUI.M, JotUI.L, JotUI.M),
            Margin = new Thickness(0, 0, 0, JotUI.M),
            BorderThickness = new Thickness(1),
        };
        card.SetResourceReference(Border.BackgroundProperty, "Brush.Surface");
        card.SetResourceReference(Border.BorderBrushProperty, "Brush.OutlineVariant");
        return card;
    }

    public static StackPanel Stack(params UIElement[] children)
    {
        var panel = new StackPanel();
        foreach (var child in children)
            panel.Children.Add(child);
        return panel;
    }

    public static StackPanel Horizontal(params UIElement[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var child in children)
        {
            if (child is FrameworkElement fe && fe.Margin == new Thickness(0))
                fe.Margin = new Thickness(0, 0, JotUI.Xs, 0);
            panel.Children.Add(child);
        }
        return panel;
    }

    /// <summary>Text on the left, control on the right (a settings row).</summary>
    public static Grid Row(UIElement left, UIElement right)
    {
        var grid = new Grid { Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(JotUI.S) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    /// <summary>Text on the left, as long as it is, and a control that takes the rest of the row (a field of any length).</summary>
    public static Grid Fill(UIElement left, UIElement right)
    {
        var grid = new Grid { Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(JotUI.S) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    public static CheckBox Toggle(string header, bool isChecked, Action<bool> changed)
    {
        var toggle = new CheckBox { Content = header, IsChecked = isChecked, FontSize = JotUI.Body, VerticalContentAlignment = VerticalAlignment.Center };
        Ref(toggle, Control.ForegroundProperty, "Brush.OnSurface");
        toggle.Checked += (_, _) => changed(true);
        toggle.Unchecked += (_, _) => changed(false);
        return toggle;
    }

    public static ComboBox Combo(IReadOnlyList<string> items, string current, Action<string> changed, double width = 280)
    {
        var combo = new ComboBox { Width = width, FontSize = JotUI.Body };
        foreach (var item in items)
            combo.Items.Add(item);
        combo.SelectedIndex = Math.Max(0, items.ToList().IndexOf(current));
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0)
                changed(items[combo.SelectedIndex]);
        };
        return combo;
    }

    private sealed record Option<T>(string Description, T Item);

    public static ComboBox Combo<T>(IReadOnlyList<T> items, T current, Action<T> changed, Func<T, string> describe, double width = 280)
    {
        var combo = new ComboBox { Width = width, FontSize = JotUI.Body, DisplayMemberPath = nameof(Option<T>.Description) };
        foreach (var item in items)
            combo.Items.Add(new Option<T>(describe(item), item));
        var index = items.ToList().IndexOf(current);
        combo.SelectedIndex = index >= 0 ? index : 0;
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is Option<T> option)
                changed(option.Item);
        };
        return combo;
    }

    /// <summary>A list as wide as its longest line: nothing is cut off (the works of a button have long names), and lists
    /// with the same lines are as wide as each other. Measured in the font of the list.</summary>
    public static ComboBox ComboFit<T>(IReadOnlyList<T> items, T current, Action<T> changed, Func<T, string> describe, double minWidth = 150)
    {
        var combo = Combo(items, current, changed, describe, width: double.NaN);
        double widest = 0;
        var typeface = new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        foreach (var item in items)
        {
            var line = new FormattedText(describe(item) ?? "", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, JotUI.Body, Brushes.Black, 1.0);          // only the width is asked of it
            widest = Math.Max(widest, line.Width);
        }
        combo.Width = Math.Max(minWidth, Math.Ceiling(widest) + 32);      // the longest line, the padding of the list and its arrow
        return combo;
    }

    /// <summary>A field that takes the rest of the row, and a button after it (a field alone in a row takes the whole row).</summary>
    public static Grid FieldAndButton(UIElement field, UIElement button)
    {
        var grid = new Grid { Margin = new Thickness(0, JotUI.Xs, 0, JotUI.Xs) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        if (button is FrameworkElement element)
            element.Margin = new Thickness(JotUI.Xs, JotUI.Xs, 0, 0);
        Grid.SetColumn(field, 0);
        Grid.SetColumn(button, 1);
        grid.Children.Add(field);
        grid.Children.Add(button);
        return grid;
    }

    public static Button Button(string text, Action onClick, bool primary = false, double width = 0)
    {
        var button = new Button
        {
            Content = text,
            Padding = new Thickness(JotUI.M, JotUI.Xs, JotUI.M, JotUI.Xs),
            Margin = new Thickness(0, JotUI.Xs, JotUI.Xs, 0),
            FontSize = JotUI.Body,
            MinWidth = width,
        };
        if (primary)
        {
            Ref(button, Control.BackgroundProperty, "Brush.Primary");
            Ref(button, Control.ForegroundProperty, "Brush.OnPrimary");
            button.BorderThickness = new Thickness(0);
        }
        button.Click += (_, _) => onClick();
        return button;
    }

    public static TextBox TextBox(string text, Action<string> changed, double width = 360)
    {
        var box = new TextBox
        {
            Text = text,
            Width = width,
            FontSize = JotUI.Body,
            Padding = new Thickness(JotUI.Xs, JotUI.Xs - 2, JotUI.Xs, JotUI.Xs - 2),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        box.TextChanged += (_, _) => changed(box.Text);
        return box;
    }

    public static PasswordBox Password(string watermark = "")
    {
        var box = new PasswordBox { Width = 360, FontSize = JotUI.Body, Padding = new Thickness(JotUI.Xs, JotUI.Xs - 2, JotUI.Xs, JotUI.Xs - 2) };
        if (watermark.Length > 0)
            box.ToolTip = watermark;
        return box;
    }

    public static Separator Line() => new() { Margin = new Thickness(0, JotUI.S, 0, JotUI.S) };

    public static ScrollViewer Scroll(UIElement content) => new()
    {
        Content = content,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(JotUI.Xl, JotUI.L, JotUI.Xl, JotUI.L),
    };

    /// <summary>Page header: title + subtitle, then a scrollable body.</summary>
    public static DockPanel Page(string title, UIElement body, params UIElement[] extra)
    {
        var page = new DockPanel { LastChildFill = true };
        var header = new StackPanel { Margin = new Thickness(JotUI.Xl, JotUI.L, JotUI.Xl, JotUI.S) };
        header.Children.Add(Title(title));
        foreach (var e in extra)
            header.Children.Add(e);
        DockPanel.SetDock(header, Dock.Top);
        page.Children.Add(header);
        page.Children.Add(Scroll(body));
        return page;
    }

    public static ListBox List(double height = 360)
    {
        var list = new ListBox { Height = height, FontSize = JotUI.Body, BorderThickness = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        list.SetResourceReference(Border.BorderBrushProperty, "Brush.OutlineVariant");
        return list;
    }
}
