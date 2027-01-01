using System.Globalization;
using System.Resources;
using Avalonia.Media;
using Avalonia.Threading;

namespace Printman.Desktop.Localization;

/// <summary>
/// Looks up UI text from <c>Resources/Strings.resx</c> (neutral English) and optional satellite catalogs
/// such as <c>Strings.ar.resx</c>. Uses only <see cref="ResourceManager"/>, so it adds no NuGet package.
/// Scope: window text, tray text, and status or error messages shown to the user.
/// Log text, CLI output from <c>src/Printman</c>, URLs, and protocol names stay untranslated.
/// </summary>
public static class Loc
{
    private static readonly ResourceManager Manager =
        new("Printman.Desktop.Resources.Strings", typeof(Loc).Assembly);

    private static CultureInfo _culture = CultureInfo.CurrentUICulture;

    /// <summary>Test seam: replaces the resource catalog for one run. Return null to fall back to English.</summary>
    internal static Func<string, CultureInfo, string?>? CatalogOverride { get; set; }

    /// <summary>Raised on the UI thread after <see cref="Culture"/> changes. Windows and the tray menu refresh on it.</summary>
    public static event Action? CultureChanged;

    /// <summary>UI culture. Defaults to the OS UI culture. Setting it refreshes bound text live.</summary>
    public static CultureInfo Culture
    {
        get => _culture;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (Equals(_culture, value))
            {
                return;
            }
            _culture = value;
            RaiseCultureChanged();
        }
    }

    /// <summary>
    /// Subscribers update Avalonia bindings, which throw off the UI thread. Raise the event directly on the
    /// UI thread and post it from any other thread.
    /// </summary>
    private static void RaiseCultureChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            CultureChanged?.Invoke();
        }
        else
        {
            Dispatcher.UIThread.Post(() => CultureChanged?.Invoke());
        }
    }

    /// <summary>
    /// Layout direction for the active catalog. RTL only applies when a catalog for the culture exists:
    /// an Arabic OS with English text must not mirror the layout.
    /// </summary>
    public static FlowDirection FlowDirection =>
        Culture.TextInfo.IsRightToLeft && HasCatalog(Culture)
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;

    /// <summary>True when a catalog for exactly this culture (or its parent language) is available.</summary>
    public static bool HasCatalog(CultureInfo culture)
    {
        if (CatalogOverride != null)
        {
            return true;
        }

        for (var c = culture; !Equals(c, CultureInfo.InvariantCulture); c = c.Parent)
        {
            try
            {
                typeof(Loc).Assembly.GetSatelliteAssembly(c);
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
            {
                // No satellite assembly (Strings.<culture>.resx) for this culture.
            }
        }
        return false;
    }

    /// <summary>Returns the text for <paramref name="key"/>. A missing key returns the key itself.</summary>
    public static string Get(string key)
    {
        var culture = Culture;
        if (CatalogOverride?.Invoke(key, culture) is { } overridden)
        {
            return overridden;
        }
        return Manager.GetString(key, culture) ?? key;
    }

    /// <summary>Formats a catalog string with the active culture.</summary>
    public static string Format(string key, params object?[] args) =>
        string.Format(Culture, Get(key), args);

    /// <summary>
    /// Picks <c>{baseKey}_{Category}</c> for the active culture and formats it with <paramref name="count"/> as {0}.
    /// English uses One and Other. Arabic also uses Zero, Two, Few, and Many. Missing categories fall back to Other.
    /// </summary>
    public static string Plural(string baseKey, long count)
    {
        var category = PluralCategory(Culture, count);
        var template = TryGet($"{baseKey}_{category}") ?? Get($"{baseKey}_Other");
        return string.Format(Culture, template, count);
    }

    private static string? TryGet(string key)
    {
        var text = Get(key);
        return string.Equals(text, key, StringComparison.Ordinal) ? null : text;
    }

    /// <summary>Neutral English text for a key, ignoring the active culture and any test override.</summary>
    internal static string English(string key) =>
        Manager.GetString(key, CultureInfo.InvariantCulture) ?? key;

    internal static string PluralCategoryForTests(string language, long n) =>
        PluralCategory(CultureInfo.GetCultureInfo(language), n);

    internal static string PluralCategory(CultureInfo culture, long n)
    {
        if (culture.TwoLetterISOLanguageName == "ar")
        {
            long mod100 = Math.Abs(n) % 100;
            return n switch
            {
                0 => "Zero",
                1 => "One",
                2 => "Two",
                _ when mod100 is >= 3 and <= 10 => "Few",
                _ when mod100 is >= 11 and <= 99 => "Many",
                _ => "Other"
            };
        }
        return n == 1 ? "One" : "Other";
    }

    /// <summary>
    /// Applies <see cref="FlowDirection"/> to <paramref name="target"/> now and after each culture change.
    /// The hook is removed when <paramref name="target"/> closes.
    /// </summary>
    public static void FollowFlowDirection(Avalonia.Controls.Window target)
    {
        target.FlowDirection = FlowDirection;

        void OnChanged() => Dispatcher.UIThread.Post(() => target.FlowDirection = FlowDirection);
        CultureChanged += OnChanged;
        target.Closed += (_, _) => CultureChanged -= OnChanged;
    }
}
