using System.Drawing;
using Printman.Core.Abstractions;

namespace Printman.Tests.Fakes;

/// <summary>Windows-only part: the GDI+ drawing contract.</summary>
public sealed partial class FakeDocumentRenderer : IGdiDocumentRenderer
{
    public Task RenderPageAsync(string filePath, int pageNumber, Graphics graphics, Rectangle printableArea, int dpi, bool fitToPage)
    {
        RenderedPages++;
        return Task.CompletedTask;
    }
}
