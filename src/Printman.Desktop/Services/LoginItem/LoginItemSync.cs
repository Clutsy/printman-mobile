using System.Diagnostics;
using Printman.Services;

namespace Printman.Desktop.Services;

/// <summary>
/// Reconciles the saved setting with the real OS entry on every launch.
/// The OS state wins: a missing or OS-disabled entry turns the setting off.
/// An enabled entry that points at an older path is rewritten (self-heal), because release
/// binaries and app bundles have versioned paths. Self-heal never re-creates a missing or
/// disabled entry.
/// </summary>
internal static class LoginItemSync
{
    /// <summary>What one reconciliation did.</summary>
    internal readonly record struct Outcome(bool SelfHealed, bool SettingChanged);

    public static Outcome Apply(ILoginItemService service, SettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(settings);

        LoginItemStatus status;
        try
        {
            status = service.GetState();
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"LoginItem: {ex.Message}");
            return default;
        }

        // A moved or volatile bundle is never healed, and an off entry is never turned back on.
        bool healed = false;
        if (status.State == LoginItemState.Enabled
            && !LoginItemPaths.TargetEquals(status.Target, service.CurrentTarget)
            && service.IsSupportedLocation(service.CurrentTarget))
        {
            try
            {
                service.Enable(service.CurrentTarget);
                healed = true;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"LoginItem: {ex.Message}");
            }
        }

        bool osOn = healed || status.State == LoginItemState.Enabled;
        bool changed = false;
        if (settings.Current.General.LaunchAtLogin != osOn)
        {
            settings.Update(s => s.General.LaunchAtLogin = osOn);
            changed = true;
        }

        return new Outcome(healed, changed);
    }
}