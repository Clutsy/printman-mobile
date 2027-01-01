using Printman.Core.Models;

namespace Printman.Tests.Models;

[TestClass]
public sealed class FeatureFlagsTests
{
    private static FeatureFlagDefinition Flag(string id, bool defaultValue, Version? removeBy = null) =>
        new()
        {
            Id = id,
            DefaultValue = defaultValue,
            Description = "test flag",
            RemoveBy = removeBy,
        };

    [TestMethod]
    public void Registry_HasNoExpiredFlags()
    {
        var expired = FeatureFlags.FindExpired(FeatureFlags.All, FeatureFlags.CurrentAssemblyVersion);

        Assert.AreEqual(0, expired.Count, "No production flag may be past its removeBy version.");
    }

    [TestMethod]
    public void CurrentAssemblyVersion_IsResolvedAboveTheStaticDefault()
    {
        // Directory.Build.targets resolves the assembly version from a git tag (v*), falling back
        // to the latest "## [x.y.z]" heading in CHANGELOG.md when the clone has no tags. A clone
        // that resolves to the SDK default 1.0.0 would let every removeBy gate pass by mistake.
        var version = FeatureFlags.CurrentAssemblyVersion;

        Assert.IsTrue(version > new Version(1, 0, 0),
            $"Expected an assembly version above 1.0.0, got {version}. Version resolution lives in Directory.Build.targets.");
    }

    [TestMethod]
    public void IsEnabled_ReturnsDefault_WhenNoOverride()
    {
        var registry = new[] { Flag("on", true), Flag("off", false) };

        Assert.IsTrue(FeatureFlags.IsEnabled(registry, new Dictionary<string, bool>(), "on"));
        Assert.IsFalse(FeatureFlags.IsEnabled(registry, new Dictionary<string, bool>(), "off"));
    }

    [TestMethod]
    public void IsEnabled_OverrideWins()
    {
        var registry = new[] { Flag("on", true) };
        var overrides = new Dictionary<string, bool> { ["on"] = false };

        Assert.IsFalse(FeatureFlags.IsEnabled(registry, overrides, "on"));
    }

    [TestMethod]
    public void IsEnabled_UnknownId_ReturnsFalse()
    {
        var registry = new[] { Flag("on", true) };

        Assert.IsFalse(FeatureFlags.IsEnabled(registry, new Dictionary<string, bool>(), "missing"));
    }

    [TestMethod]
    public void FindExpired_ReturnsFlagsAtOrPastRemoveBy()
    {
        var registry = new[]
        {
            Flag("expired", true, new Version(1, 0, 0)),
            Flag("current", true, new Version(2, 3, 0)),
            Flag("future", true, new Version(9, 0, 0)),
            Flag("no-deadline", true),
        };

        var expired = FeatureFlags.FindExpired(registry, new Version(2, 3, 0));

        CollectionAssert.AreEquivalent(new[] { "expired", "current" }, expired.Select(f => f.Id).ToArray());
    }
}
