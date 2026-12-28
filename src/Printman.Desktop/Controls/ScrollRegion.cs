using Avalonia;
using Avalonia.Controls;

namespace Printman.Desktop.Controls;

/// <summary>
/// A list in a star row needs a finite initial measure when the enclosing page can scroll.
/// Reserve one row for the list. The grid stretches it into the remaining space during arrange.
/// </summary>
public sealed class ScrollRegion : Decorator
{
    protected override Size MeasureOverride(Size availableSize) =>
        base.MeasureOverride(new Size(availableSize.Width, Math.Min(availableSize.Height, MinHeight)));
}
