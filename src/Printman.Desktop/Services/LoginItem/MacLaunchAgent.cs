using System.Text;

namespace Printman.Desktop.Services;

/// <summary>
/// Builds and reads the LaunchAgent property list. The agent opens the <c>.app</c> bundle through
/// LaunchServices (<c>/usr/bin/open -a</c>) instead of starting the inner binary, so macOS sees a
/// normal app launch. It carries no arguments, so a login launch follows the Start minimized setting.
/// </summary>
internal static class MacLaunchAgent
{
    /// <summary>The bundle identifier from <c>Assets/Info.plist</c>.</summary>
    public const string Label = "com.eslamx7.printman.desktop";

    public const string FileName = Label + ".plist";

    public const string OpenTool = "/usr/bin/open";

    /// <summary>The plist for one bundle path. RunAtLoad starts it at login.</summary>
    public static string Build(string bundlePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundlePath);
        var escaped = System.Security.SecurityElement.Escape(bundlePath)!;
        var sb = new StringBuilder();
        sb.Append("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
            """).Append('\n');
        AppendKey(sb, "Label");
        sb.Append("\t<string>").Append(Label).Append("</string>").Append('\n');
        AppendKey(sb, "ProgramArguments");
        sb.Append("\t<array>").Append('\n');
        sb.Append("\t\t<string>").Append(OpenTool).Append("</string>").Append('\n');
        sb.Append("\t\t<string>-a</string>").Append('\n');
        sb.Append("\t\t<string>").Append(escaped).Append("</string>").Append('\n');
        sb.Append("\t</array>").Append('\n');
        AppendKey(sb, "RunAtLoad");
        sb.Append("\t<true/>").Append('\n');
        AppendKey(sb, "LimitLoadToSessionType");
        sb.Append("\t<string>Aqua</string>").Append('\n');
        sb.Append("</dict>").Append('\n');
        sb.Append("</plist>").Append('\n');
        return sb.ToString();
    }

    private static void AppendKey(StringBuilder sb, string key) =>
        sb.Append("\t<key>").Append(key).Append("</key>").Append('\n');

    /// <summary>
    /// The bundle path the agent opens, or null when the text is not a readable property list.
    /// The last <c>ProgramArguments</c> item is the bundle, after <c>/usr/bin/open -a</c>.
    /// </summary>
    public static string? ParseTarget(string plistText)
    {
        if (string.IsNullOrWhiteSpace(plistText))
        {
            return null;
        }

        try
        {
            var document = System.Xml.Linq.XDocument.Parse(plistText);
            var root = document.Root;
            if (root is null)
            {
                return null;
            }

            string? target = null;
            foreach (var key in root.Descendants("key"))
            {
                if (key.Value != "ProgramArguments")
                {
                    continue;
                }

                var array = key.ElementsAfterSelf("array").FirstOrDefault();
                var arguments = array?.Elements("string").Select(e => e.Value).ToList();
                if (arguments is { Count: > 0 })
                {
                    target = arguments[^1];
                }
            }

            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (System.Xml.XmlException)
        {
            return null;
        }
    }
}