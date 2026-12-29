using Orientation = Avalonia.Layout.Orientation;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Printman.Mobile.UI;

public class TapControl : Border
{
    private const double TapSlop = 12;
    private bool _pressed;
    private Point _pressPoint;
    public Action? Tap { get; set; }
    public bool Interactive { get; set; } = true;
    public bool Enabled => Interactive;

    public TapControl()
    {
        Background = Brushes.Transparent;
        PointerPressed += OnPressed;
        PointerReleased += OnReleased;
        PointerCaptureLost += (_, _) => ResetPress();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!Interactive) return;
        _pressed = true;
        _pressPoint = e.GetPosition(this);
        Opacity = 0.72;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_pressed) return;
        var end = e.GetPosition(this);
        var isTap = Math.Abs(end.X - _pressPoint.X) <= TapSlop && Math.Abs(end.Y - _pressPoint.Y) <= TapSlop;
        ResetPress();
        e.Pointer.Capture(null);
        e.Handled = true;
        if (Interactive && isTap) Tap?.Invoke();
    }

    private void ResetPress()
    {
        if (!_pressed) return;
        _pressed = false;
        Opacity = Interactive ? 1 : 0.45;
    }

    public void SetEnabled(bool enabled)
    {
        Interactive = enabled;
        Opacity = enabled ? 1 : 0.45;
    }
}

public sealed class TextField : Border
{
    public TextBox Input { get; }
    public event Action<string>? TextChanged;

    public TextField(string? watermark = null, string text = "", bool password = false, int maxLength = 0,
        double minHeight = 46, double fontSize = 15, bool center = false)
    {
        var p = AppTheme.P;
        Background = p.Surface;
        BorderBrush = p.Outline;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        MinHeight = minHeight;
        Input = new TextBox
        {
            Text = text,
            Watermark = watermark,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 8),
            MinHeight = minHeight - 2,
            FontSize = fontSize,
            Foreground = p.OnSurface,
            WatermarkForeground = p.OnSurfaceVariant,
            VerticalContentAlignment = VerticalAlignment.Center,
            TextAlignment = center ? TextAlignment.Center : TextAlignment.Left,
        };
        if (password) Input.PasswordChar = '•';
        if (maxLength > 0) Input.MaxLength = maxLength;
        Input.TextChanged += (_, _) => TextChanged?.Invoke(Input.Text ?? "");
        Input.GotFocus += (_, _) => BorderBrush = AppTheme.P.BrandPrimary;
        Input.LostFocus += (_, _) => BorderBrush = AppTheme.P.Outline;
        Child = Input;
    }

    public string Text
    {
        get => Input.Text ?? "";
        set
        {
            if (Input.Text != value) Input.Text = value;
        }
    }

    public void SetInvalid(bool invalid)
    {
        BorderBrush = invalid ? AppTheme.P.StatusError : AppTheme.P.Outline;
    }
}

public sealed class Selector<T> : TapControl
{
    private readonly TextBlock _label;
    private List<(T? Value, string Label)> _items = new();
    private T? _selected;
    private bool _hasSelection;

    public event Action<T?>? SelectionChanged;
    public T? Selected => _selected;

    public Selector(double minHeight = 46)
    {
        var p = AppTheme.P;
        Background = p.Surface;
        BorderBrush = p.Outline;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(12, 0);
        MinHeight = minHeight;
        _label = new TextBlock
        {
            FontSize = 15,
            Foreground = p.OnSurface,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var chevron = Ui.Icon("chevron_down", 18, p.OnSurfaceVariant, stroke: true);
        chevron.HorizontalAlignment = HorizontalAlignment.Right;
        chevron.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { _label, chevron },
        };
        Grid.SetColumn(chevron, 1);
        Child = grid;
        Tap = OpenChooser;
    }

    public void SetItems(IEnumerable<(T? Value, string Label)> items, T? selected)
    {
        _items = items.ToList();
        var index = IndexOf(selected);
        if (index < 0 && _items.Count > 0) index = 0;
        ApplyIndex(index);
    }

    public void SetSelected(T? value)
    {
        var index = IndexOf(value);
        if (index >= 0) ApplyIndex(index);
    }

    public bool ContainsValue(T? value) => IndexOf(value) >= 0;

    private int IndexOf(T? value)
    {
        for (var i = 0; i < _items.Count; i++)
        {
            if (EqualityComparer<T?>.Default.Equals(_items[i].Value, value)) return i;
        }
        return -1;
    }

    private void ApplyIndex(int index)
    {
        if (index < 0 || index >= _items.Count)
        {
            _selected = default;
            _hasSelection = false;
            _label.Text = "";
            return;
        }
        _selected = _items[index].Value;
        _hasSelection = true;
        _label.Text = _items[index].Label;
    }

    private async void OpenChooser()
    {
        if (_items.Count == 0) return;
        var selectedIndex = IndexOf(_selected);
        var labels = _items.Select(i => i.Label).ToList();
        var result = await MainView.ShowChooserAsync(labels, selectedIndex);
        if (result < 0 || result >= _items.Count) return;
        var chosen = _items[result].Value;
        if (_hasSelection && EqualityComparer<T?>.Default.Equals(chosen, _selected)) return;
        ApplyIndex(result);
        SelectionChanged?.Invoke(_selected);
    }
}

public sealed class BadgeView : Border
{
    private readonly TextBlock _text;

    public BadgeView()
    {
        CornerRadius = new CornerRadius(100);
        Padding = new Thickness(8, 3);
        _text = new TextBlock { FontSize = 11, FontWeight = FontWeight.Bold, Foreground = AppTheme.P.BadgeText };
        Child = _text;
        IsVisible = false;
    }

    public void Set(string text, IBrush background, IBrush? foreground = null)
    {
        _text.Text = text;
        _text.Foreground = foreground ?? AppTheme.P.BadgeText;
        Background = background;
        IsVisible = true;
    }
}

public static class Ui
{
    public static readonly Lazy<Bitmap> HomePrinter = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://Printman.Mobile/Assets/home_printer.png"));
        return new Bitmap(stream);
    });

    public static readonly Lazy<Bitmap> Logo = new(() =>
    {
        using var stream = AssetLoader.Open(new Uri("avares://Printman.Mobile/Assets/logo.png"));
        return new Bitmap(stream);
    });

    public static StackPanel V(double spacing = 0) => new() { Orientation = Orientation.Vertical, Spacing = spacing };
    public static StackPanel H(double spacing = 0) => new() { Orientation = Orientation.Horizontal, Spacing = spacing };

    public static TextBlock Text(string text, double size = 14, IBrush? foreground = null,
        FontWeight? weight = null, bool wrap = true, TextAlignment align = TextAlignment.Start)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = foreground ?? AppTheme.P.OnSurface,
            FontWeight = weight ?? FontWeight.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis,
            TextAlignment = align,
        };
    }

    public static TextBlock Title(string text, bool centered = false, IBrush? color = null) =>
        Text(text, 22, color ?? AppTheme.P.OnSurface, FontWeight.Bold, align: centered ? TextAlignment.Center : TextAlignment.Start);

    public static TextBlock Section(string text, IBrush? color = null, bool centered = false) =>
        Text(text, 17, color ?? AppTheme.P.OnSurface, FontWeight.Bold, align: centered ? TextAlignment.Center : TextAlignment.Start);

    public static TextBlock Body(string text, IBrush? color = null, bool bold = false) =>
        Text(text, 14, color ?? AppTheme.P.OnSurface, bold ? FontWeight.Bold : FontWeight.Normal);

    public static TextBlock Muted(string text, IBrush? color = null, bool centered = false) =>
        Text(text, 12, color ?? AppTheme.P.OnSurfaceVariant, align: centered ? TextAlignment.Center : TextAlignment.Start);

    public static TextBlock Caption(string text, bool centered = false, IBrush? color = null) =>
        Text(text, 12, color ?? AppTheme.P.OnSurfaceVariant, align: centered ? TextAlignment.Center : TextAlignment.Start);

    public static Border Card(Control child, double padding = 16, IBrush? background = null)
    {
        var p = AppTheme.P;
        return new Border
        {
            Child = child,
            Background = background ?? p.Surface,
            BorderBrush = p.OutlineSoft,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(padding),
        };
    }

    public static Border Hero(Control child)
    {
        var p = AppTheme.P;
        return new Border
        {
            Child = child,
            Background = p.Wash,
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(18, 16, 10, 16),
        };
    }

    public static Border Alert(string text, IBrush background, IBrush foreground)
    {
        return new Border
        {
            Background = background,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                Foreground = foreground,
                TextWrapping = TextWrapping.Wrap,
            },
        };
    }

    public static Border RowBox(Control child)
    {
        return new Border
        {
            Background = AppTheme.P.SurfaceVariant,
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(12),
            Child = child,
        };
    }

    public static Path Icon(string name, double size, IBrush brush, bool stroke = false)
    {
        return new Path
        {
            Data = StreamGeometry.Parse(Icons.Get(name)),
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Fill = stroke ? null : brush,
            Stroke = stroke ? brush : null,
            StrokeThickness = stroke ? 2 : 0,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static Image Image(Bitmap bitmap, double width, double height, Stretch stretch = Stretch.Uniform)
    {
        return new Image
        {
            Source = bitmap,
            Width = width,
            Height = height,
            Stretch = stretch,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    public static TapControl IconButton(string icon, string description, IBrush tint, Action tap,
        double size = 40, double iconSize = 22)
    {
        var button = new TapControl
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(size / 2),
            Child = Icon(icon, iconSize, tint),
            Tap = tap,
        };
        AutomationProperties.SetName(button, description);
        return button;
    }

    public enum ButtonKind { Primary, Tonal, Outlined, Text }

    public static TapControl Button(string text, Action tap, ButtonKind kind = ButtonKind.Primary,
        string? icon = null, bool enabled = true, bool stretch = false)
    {
        var p = AppTheme.P;
        IBrush background, foreground, border;
        switch (kind)
        {
            case ButtonKind.Primary:
                background = p.BrandPrimary; foreground = p.BrandOnPrimary; border = Brushes.Transparent; break;
            case ButtonKind.Tonal:
                background = p.BrandContainer; foreground = p.BrandOnContainer; border = Brushes.Transparent; break;
            case ButtonKind.Outlined:
                background = Brushes.Transparent; foreground = p.OnSurface; border = p.Outline; break;
            default:
                background = Brushes.Transparent; foreground = p.BrandPrimary; border = Brushes.Transparent; break;
        }
        var content = H(8);
        content.HorizontalAlignment = HorizontalAlignment.Center;
        content.VerticalAlignment = VerticalAlignment.Center;
        if (icon != null) content.Children.Add(Icon(icon, 18, foreground));
        content.Children.Add(new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = foreground,
            VerticalAlignment = VerticalAlignment.Center,
        });
        var button = new TapControl
        {
            Background = background,
            BorderBrush = border,
            BorderThickness = new Thickness(kind == ButtonKind.Outlined ? 1 : 0),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 10),
            MinHeight = 44,
            Child = content,
            Tap = tap,
            HorizontalAlignment = stretch ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
        };
        button.SetEnabled(enabled);
        AutomationProperties.SetName(button, text);
        return button;
    }

    public static void SetButtonEnabled(TapControl button, bool enabled)
    {
        button.SetEnabled(enabled);
    }

    public static TapControl Link(string text, Action tap)
    {
        var link = new TapControl
        {
            Padding = new Thickness(4),
            Child = new TextBlock
            {
                Text = text,
                FontSize = 12,
                FontWeight = FontWeight.Bold,
                Foreground = AppTheme.P.BrandPrimary,
            },
            Tap = tap,
        };
        return link;
    }

    public static Border Line(IBrush color) => new() { Height = 1, Background = color };
}
