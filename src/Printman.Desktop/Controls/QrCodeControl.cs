using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Printman.Desktop.Controls;

public sealed class QrCodeControl : Avalonia.Controls.Control
{
    public static readonly StyledProperty<string?> ValueProperty =
        AvaloniaProperty.Register<QrCodeControl, string?>(nameof(Value));

    /// <summary>Fill behind the code. Set from the <c>QrBackgroundBrush</c> theme resource.</summary>
    public static readonly StyledProperty<IBrush?> QrBackgroundProperty =
        AvaloniaProperty.Register<QrCodeControl, IBrush?>(nameof(QrBackground));

    /// <summary>Color of the dark modules. Set from the <c>QrForegroundBrush</c> theme resource.</summary>
    public static readonly StyledProperty<IBrush?> QrForegroundProperty =
        AvaloniaProperty.Register<QrCodeControl, IBrush?>(nameof(QrForeground));

    private bool[,]? _matrix;

    static QrCodeControl()
    {
        AffectsRender<QrCodeControl>(ValueProperty, QrBackgroundProperty, QrForegroundProperty);
    }

    /// <summary>A QR code is a picture. Mirroring it in RTL would break scanning.</summary>
    protected override bool BypassFlowDirectionPolicies => true;

    public string? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? QrBackground
    {
        get => GetValue(QrBackgroundProperty);
        set => SetValue(QrBackgroundProperty, value);
    }

    public IBrush? QrForeground
    {
        get => GetValue(QrForegroundProperty);
        set => SetValue(QrForegroundProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty)
        {
            _matrix = string.IsNullOrWhiteSpace(Value) ? null : Services.QrCodeGenerator.Encode(Value);
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var bounds = Bounds;
        if (QrBackground is { } background)
        {
            context.FillRectangle(background, new Rect(0, 0, bounds.Width, bounds.Height));
        }

        if (_matrix == null || QrForeground is not { } foreground)
        {
            return;
        }

        int modules = _matrix.GetLength(0);
        const int quietZone = 2;
        int total = modules + quietZone * 2;
        double side = Math.Min(bounds.Width, bounds.Height);
        // Whole-pixel modules keep the edges crisp. The code is centered in the leftover space.
        double cell = Math.Max(1, Math.Floor(side / total));
        double drawn = cell * total;
        double offsetX = Math.Round((bounds.Width - drawn) / 2.0);
        double offsetY = Math.Round((bounds.Height - drawn) / 2.0);

        for (int y = 0; y < modules; y++)
        {
            for (int x = 0; x < modules; x++)
            {
                if (_matrix[y, x])
                {
                    var rect = new Rect(
                        offsetX + (x + quietZone) * cell,
                        offsetY + (y + quietZone) * cell,
                        cell,
                        cell);
                    context.FillRectangle(foreground, rect);
                }
            }
        }
    }
}
