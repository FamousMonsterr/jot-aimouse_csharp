using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace AiMouseDictation.App.Design;

/// <summary>Jot's design tokens (Material 3 light/dark values from DesignTokens.swift).</summary>
public static class JotUI
{
    public static readonly Color Primary = Color.FromRgb(0x0B, 0x57, 0xD0);
    public static readonly Color[] Quad =
    [
        Color.FromRgb(0x42, 0x85, 0xF4), Color.FromRgb(0xEA, 0x43, 0x35), Color.FromRgb(0xFB, 0xBC, 0x04), Color.FromRgb(0x34, 0xA8, 0x53),
    ];
    public static readonly Color GoogleBlue = Color.FromRgb(0x42, 0x85, 0xF4);

    public static readonly (Color Light, Color Dark) PrimaryPair = (Color.FromRgb(0x0B, 0x57, 0xD0), Color.FromRgb(0xA8, 0xC7, 0xFA));
    public static readonly (Color Light, Color Dark) OnPrimaryPair = (Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x06, 0x2E, 0x6F));
    public static readonly (Color Light, Color Dark) PrimaryContainerPair = (Color.FromRgb(0xD3, 0xE3, 0xFD), Color.FromRgb(0x08, 0x42, 0xA0));
    public static readonly (Color Light, Color Dark) OnPrimaryContainerPair = (Color.FromRgb(0x04, 0x1E, 0x49), Color.FromRgb(0xD3, 0xE3, 0xFD));
    public static readonly (Color Light, Color Dark) SurfacePair = (Color.FromRgb(0xFF, 0xFF, 0xFF), Color.FromRgb(0x1E, 0x1F, 0x20));
    public static readonly (Color Light, Color Dark) SurfaceContainerPair = (Color.FromRgb(0xF0, 0xF4, 0xF9), Color.FromRgb(0x28, 0x29, 0x2A));
    public static readonly (Color Light, Color Dark) WindowBackgroundPair = (Color.FromRgb(0xF8, 0xFA, 0xFD), Color.FromRgb(0x13, 0x13, 0x14));
    public static readonly (Color Light, Color Dark) OnSurfacePair = (Color.FromRgb(0x1F, 0x1F, 0x1F), Color.FromRgb(0xE3, 0xE3, 0xE3));
    public static readonly (Color Light, Color Dark) OnSurfaceVariantPair = (Color.FromRgb(0x44, 0x47, 0x46), Color.FromRgb(0xC4, 0xC7, 0xC5));
    public static readonly (Color Light, Color Dark) OutlinePair = (Color.FromRgb(0x74, 0x77, 0x75), Color.FromRgb(0x8E, 0x91, 0x8F));
    public static readonly (Color Light, Color Dark) OutlineVariantPair = (Color.FromRgb(0xC4, 0xC7, 0xC5), Color.FromRgb(0x44, 0x47, 0x46));
    public static readonly (Color Light, Color Dark) ErrorPair = (Color.FromRgb(0xB3, 0x26, 0x1E), Color.FromRgb(0xF2, 0xB8, 0xB5));
    public static readonly (Color Light, Color Dark) ErrorContainerPair = (Color.FromRgb(0xF9, 0xDE, 0xDC), Color.FromRgb(0x8C, 0x1D, 0x18));
    public static readonly (Color Light, Color Dark) OnErrorContainerPair = (Color.FromRgb(0x41, 0x0E, 0x0B), Color.FromRgb(0xF9, 0xDE, 0xDC));
    public static readonly (Color Light, Color Dark) SuccessPair = (Color.FromRgb(0x14, 0x6C, 0x2E), Color.FromRgb(0x6D, 0xD5, 0x8C));

    // Spacing (4pt grid)
    public const double Xxs = 4, Xs = 8, S = 12, M = 16, L = 20, Xl = 24, Xxl = 32;
    // Radius
    public const double RadiusXs = 4, RadiusSmall = 8, RadiusMedium = 12, RadiusLarge = 16, RadiusXl = 28;
    // Type sizes in DIPs (pt × 96/72)
    public const double LabelSmall = 11 * 96 / 72, Label = 12 * 96 / 72, Body = 14 * 96 / 72, BodyLarge = 16 * 96 / 72, Title = 16 * 96 / 72, Headline = 24 * 96 / 72;
}

/// <summary>Light/dark palette following the Windows app theme. Brushes live in application
/// resources under the keys below and are swapped when the theme changes.</summary>
public static class Theme
{
    public static readonly string[] Keys =
    [
        "Brush.Primary", "Brush.OnPrimary", "Brush.PrimaryContainer", "Brush.OnPrimaryContainer", "Brush.Surface", "Brush.SurfaceContainer",
        "Brush.WindowBackground", "Brush.OnSurface", "Brush.OnSurfaceVariant", "Brush.Outline", "Brush.OutlineVariant", "Brush.Error",
        "Brush.ErrorContainer", "Brush.OnErrorContainer", "Brush.Success", "Brush.GoogleBlue", "Brush.Quad0", "Brush.Quad1", "Brush.Quad2", "Brush.Quad3", "Brush.CardShadow",
    ];

    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static Color Pick((Color Light, Color Dark) pair) => IsDark ? pair.Dark : pair.Light;

    public static Brush Get(string key) => Application.Current.TryFindResource(key) as Brush ?? Brushes.Transparent;

    public static Brush Primary => Get("Brush.Primary");
    public static Brush OnSurface => Get("Brush.OnSurface");
    public static Brush OnSurfaceVariant => Get("Brush.OnSurfaceVariant");
    public static Brush Surface => Get("Brush.Surface");
    public static Brush SurfaceContainer => Get("Brush.SurfaceContainer");
    public static Brush WindowBackground => Get("Brush.WindowBackground");
    public static Brush Outline => Get("Brush.Outline");
    public static Brush OutlineVariant => Get("Brush.OutlineVariant");
    public static Brush Error => Get("Brush.Error");
    public static Brush Success => Get("Brush.Success");

    /// <summary>Reads the Windows setting (AppsUseLightTheme) and applies it. Call once on the UI thread.</summary>
    public static void Initialize()
    {
        Apply(!SystemUsesLightTheme());
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General && e.Category != UserPreferenceCategory.Color)
                return;
            var dark = !SystemUsesLightTheme();
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                if (dark != IsDark)
                    Apply(dark);
            });
        };
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is not int i || i != 0;
        }
        catch
        {
            return true;
        }
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        var resources = Application.Current.Resources;
        void Set(string key, Color color) => resources[key] = new SolidColorBrush(color);
        Set("Brush.Primary", Pick(JotUI.PrimaryPair));
        Set("Brush.OnPrimary", Pick(JotUI.OnPrimaryPair));
        Set("Brush.PrimaryContainer", Pick(JotUI.PrimaryContainerPair));
        Set("Brush.OnPrimaryContainer", Pick(JotUI.OnPrimaryContainerPair));
        Set("Brush.Surface", Pick(JotUI.SurfacePair));
        Set("Brush.SurfaceContainer", Pick(JotUI.SurfaceContainerPair));
        Set("Brush.WindowBackground", Pick(JotUI.WindowBackgroundPair));
        Set("Brush.OnSurface", Pick(JotUI.OnSurfacePair));
        Set("Brush.OnSurfaceVariant", Pick(JotUI.OnSurfaceVariantPair));
        Set("Brush.Outline", Pick(JotUI.OutlinePair));
        Set("Brush.OutlineVariant", Pick(JotUI.OutlineVariantPair));
        Set("Brush.Error", Pick(JotUI.ErrorPair));
        Set("Brush.ErrorContainer", Pick(JotUI.ErrorContainerPair));
        Set("Brush.OnErrorContainer", Pick(JotUI.OnErrorContainerPair));
        Set("Brush.Success", Pick(JotUI.SuccessPair));
        Set("Brush.GoogleBlue", JotUI.GoogleBlue);
        for (var i = 0; i < 4; i++)
            Set("Brush.Quad" + i, JotUI.Quad[i]);
        Set("Brush.CardShadow", Color.FromArgb(dark ? (byte)0x66 : (byte)0x24, 0, 0, 0));
        Changed?.Invoke();
    }
}
