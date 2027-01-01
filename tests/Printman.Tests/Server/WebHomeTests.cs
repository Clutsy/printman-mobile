using Printman.Server;

namespace Printman.Tests.Server;

[TestClass]
public sealed class WebHomeTests
{
    [TestMethod]
    public void Home_ExposesKeyboardUploadAndLiveConnectionStatus()
    {
        var html = WebAssets.IndexHtml;
        StringAssert.Contains(html, """<button type="button" id="dropZone" """);
        StringAssert.Contains(html, """id="connBadge" role="status" """);
        StringAssert.Contains(html, """<h1>Print a document</h1>""");
    }
}
