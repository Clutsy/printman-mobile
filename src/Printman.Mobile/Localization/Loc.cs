using System.Globalization;
using System.Resources;

namespace Printman.Mobile;

/// <summary>Localized strings from Localization/Strings*.resx (six languages).</summary>
public static class Loc
{
    private static readonly ResourceManager Rm =
        new("Printman.Mobile.Localization.Strings", typeof(Loc).Assembly);

    private static CultureInfo _system = CultureInfo.CurrentUICulture;
    public static CultureInfo Current { get; private set; } = CultureInfo.CurrentUICulture;

    public static void CaptureSystemCulture()
    {
        _system = CultureInfo.CurrentUICulture;
        Current = _system;
    }

    public static void Apply(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag) || tag == "system")
        {
            Current = _system;
        }
        else
        {
            try { Current = CultureInfo.GetCultureInfo(tag); }
            catch { Current = _system; }
        }
        CultureInfo.DefaultThreadCurrentUICulture = Current;
        CultureInfo.DefaultThreadCurrentCulture = Current;
    }

    public static string T(string key, params object?[] args)
    {
        var value = Rm.GetString(key, Current) ?? key;
        return args.Length == 0 ? value : string.Format(CultureInfo.InvariantCulture, value, args);
    }

    public static string FilesCount(int count) =>
        T(count == 1 ? "files_count_one" : "files_count_other", count);
}
