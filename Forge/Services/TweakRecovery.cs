using Forge.Models;

namespace Forge.Services;

internal static class TweakRecovery
{
    internal static bool CanRestoreCatalogDefaults(TweakItem tweak)
    {
        var registry = tweak.Registry?.Where(entry => entry.Values == null).ToArray() ?? [];
        var services = tweak.Services?.ToArray() ?? [];
        bool undoScript = !string.IsNullOrWhiteSpace(tweak.UndoScript);
        bool hasApplyScript = !string.IsNullOrWhiteSpace(tweak.InvokeScript);
        return !tweak.IsCombobox && (!hasApplyScript || undoScript) &&
            registry.All(entry => entry.OriginalValue != null) &&
            services.All(entry => !string.IsNullOrWhiteSpace(entry.OriginalType)) &&
            (undoScript || registry.Length > 0 || services.Length > 0);
    }

    internal static string Describe(TweakItem tweak)
    {
        if (tweak.Id == "AddUltPerf")
            return "Recovery option: switch to Balanced. This leaves the added power profile in place.";
        if (tweak.Id == "OOSUbutton")
            return "Opens the publisher’s website. Forge applies no changes.";
        if (tweak.IsCombobox)
            return "Record your current setting before continuing. Forge does not save the previous value.";
        if (!CanRestoreCatalogDefaults(tweak))
            return "This action has no complete reversal in Forge. Back up the affected settings before applying it.";
        return "Restore defaults writes the defaults listed in the Forge catalog. Your previous values are not saved.";
    }
}
