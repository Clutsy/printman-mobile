using Avalonia.Data;
using Avalonia.Markup.Xaml;

namespace Printman.Desktop.Localization;

/// <summary>
/// XAML access to the catalog: <c>Content="{loc:Loc Action_Refresh}"</c> with
/// <c>xmlns:loc="clr-namespace:Printman.Desktop.Localization"</c>.
/// The result is a one-way binding to <see cref="LocalizationSource"/>, so it follows <see cref="Loc.Culture"/>.
/// </summary>
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key)
    {
        Key = key;
    }

    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) =>
        new ReflectionBinding($"[{Key}]")
        {
            Source = LocalizationSource.Instance,
            Mode = BindingMode.OneWay
        };
}
