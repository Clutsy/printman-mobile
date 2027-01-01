namespace Printman.Core.Models;

/// <summary>
/// One feature flag in the registry. A flag has an id, a default value, a description,
/// and a removeBy version. A unit test fails when the app version passes removeBy.
/// </summary>
public sealed record FeatureFlagDefinition
{
    public required string Id { get; init; }

    public bool DefaultValue { get; init; }

    public required string Description { get; init; }

    /// <summary>App version where this flag must be removed. Null means no deadline.</summary>
    public Version? RemoveBy { get; init; }
}

/// <summary>
/// The single feature flag registry. Flags live in the settings features section.
/// </summary>
public static class FeatureFlags
{
    // T1 ships no real flags. Append FeatureFlagDefinition entries here when a feature launches.
    private static readonly FeatureFlagDefinition[] Definitions = [];

    public static IReadOnlyList<FeatureFlagDefinition> All => Definitions;

    /// <summary>
    /// Resolves a flag. A features override wins. Otherwise the flag default applies.
    /// An unknown id returns false.
    /// </summary>
    public static bool IsEnabled(
        IReadOnlyList<FeatureFlagDefinition> registry,
        IReadOnlyDictionary<string, bool> overrides,
        string id)
    {
        var flag = registry.FirstOrDefault(f => StringComparer.Ordinal.Equals(f.Id, id));
        if (flag is null)
        {
            return false;
        }
        return overrides.TryGetValue(id, out var on) ? on : flag.DefaultValue;
    }

    public static Version CurrentAssemblyVersion =>
        typeof(FeatureFlags).Assembly.GetName().Version!;

    /// <summary>Returns every flag whose removeBy version the app has reached or passed.</summary>
    public static IReadOnlyList<FeatureFlagDefinition> FindExpired(
        IReadOnlyList<FeatureFlagDefinition> flags,
        Version assemblyVersion) =>
        flags.Where(f => f.RemoveBy is not null && assemblyVersion >= f.RemoveBy).ToList();
}
