using System.Text.RegularExpressions;
using Printman.Server;

namespace Printman.Tests.Server;

/// <summary>Guards the web UI color policy wiring. The page has no JS test harness, so these read the source.</summary>
[TestClass]
public sealed class WebUiColorPolicyTests
{
    private static string FunctionBody(string html, string name)
    {
        var start = html.IndexOf($"function {name}(", StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, start, $"function {name} is missing.");
        var open = html.IndexOf('{', start);
        int depth = 0;
        for (int i = open; i < html.Length; i++)
        {
            if (html[i] == '{') depth++;
            else if (html[i] == '}' && --depth == 0) return html[open..(i + 1)];
        }
        throw new AssertFailedException($"function {name} has no closing brace.");
    }

    [TestMethod]
    public void ColorSelect_IsDescribedByThePolicyNote()
    {
        var html = WebAssets.IndexHtml;

        Assert.IsTrue(Regex.IsMatch(html, "<select[^>]*id=\"colorSelect\"[^>]*aria-describedby=\"colorPolicyNote\""),
            "Screen readers must read why the color menu is disabled.");
        StringAssert.Contains(html, "id=\"colorPolicyNote\"");
    }

    [TestMethod]
    public void SavedSettings_KeepTheUsersOwnColor_NotTheForcedValue()
    {
        var html = WebAssets.IndexHtml;

        var save = FunctionBody(html, "saveCurrentSettings");
        Assert.IsFalse(save.Contains("getElementById('colorSelect')"),
            "Saving must not read the menu, because the policy forces it to 'mono'.");
        StringAssert.Contains(save, "state.userColor");

        var apply = FunctionBody(html, "applyMonochromePolicy");
        Assert.IsFalse(apply.Contains("select.value = 'default'"),
            "Lifting the policy must restore the user's choice, not reset to default.");
        StringAssert.Contains(apply, "select.value = state.userColor");
    }
}
