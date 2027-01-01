using System.ComponentModel;

namespace Printman.Desktop.Localization;

/// <summary>
/// Binding source for <see cref="LocExtension"/>. The indexer returns catalog text and raises
/// <c>Item[]</c> when the culture changes, so every bound label updates without rebuilding windows.
/// </summary>
public sealed class LocalizationSource : INotifyPropertyChanged
{
    public static LocalizationSource Instance { get; } = new();

    private LocalizationSource()
    {
        Loc.CultureChanged += () =>
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        };
    }

    public string this[string key] => Loc.Get(key);

    public event PropertyChangedEventHandler? PropertyChanged;
}
