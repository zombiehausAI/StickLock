namespace StickLock.Models;

/// <summary>
/// A coarse grouping of game actions used to color-code the controller schematic. Star Citizen has ~40 raw action
/// categories, far too many to tell apart by color, so they collapse into a handful of families.
/// </summary>
public sealed record BindingFamily(string Key, string Label, string Color);

public static class BindingFamilies {
    public static readonly BindingFamily Flight = new("flight", "Flight", "#38BDF8");
    public static readonly BindingFamily Weapons = new("weapons", "Weapons", "#F87171");
    public static readonly BindingFamily Targeting = new("targeting", "Targeting & Scanning", "#FACC15");
    public static readonly BindingFamily Power = new("power", "Power & Defense", "#C084FC");
    public static readonly BindingFamily Cockpit = new("cockpit", "Cockpit & Systems", "#2DD4BF");
    public static readonly BindingFamily Utility = new("utility", "Mining & Utility", "#FB923C");
    public static readonly BindingFamily OnFoot = new("onfoot", "On Foot & Vehicles", "#A3E635");
    public static readonly BindingFamily Other = new("other", "Other", "#94A3B8");

    /// <summary>Display order for legends and grouped lists.</summary>
    public static readonly IReadOnlyList<BindingFamily> All = new[] {
        Flight, Weapons, Targeting, Power, Cockpit, Utility, OnFoot, Other
    };

    public static BindingFamily Classify(string? category) {
        var c = (category ?? string.Empty).ToLowerInvariant();
        if (c.Length == 0) {
            return Other;
        }

        // Order matters: "Spaceship Targeting Advanced" must hit targeting before anything generic, and
        // "Vehicle Mfd" is a cockpit display, not a ground vehicle.
        if (Has(c, "target", "scanning", "radar", "hailing", "ping")) return Targeting;
        if (Has(c, "weapon", "missile", "turret", "gun")) return Weapons;
        if (Has(c, "power", "shield", "defensive", "countermeasure")) return Power;
        if (Has(c, "mining", "salvage", "tractor", "refuel")) return Utility;
        if (Has(c, "mfd", "cockpit", "seat", "lights", "hud", "mapui", "optical")) return Cockpit;
        if (Has(c, "flight", "docking", "quantum", "camera")) return Flight;
        if (Has(c, "player", "ground", "prone", "zero gravity", "emote", "spectator", "stopwatch")) return OnFoot;
        return Other;
    }

    public static BindingFamily Classify(ControllerMappingItem item) => Classify(item.DisplayCategory);

    private static bool Has(string text, params string[] needles) {
        foreach (var n in needles) {
            if (text.Contains(n, StringComparison.Ordinal)) {
                return true;
            }
        }
        return false;
    }

    // Lead-in words that repeat what the pin's color and the tooltip already say. Longest first.
    private static readonly string[] FillerPrefixes = {
        "Engineering Assignment ", "Tractor Beam ", "Toggle ", "Weapon ", "Salvage ", "Ifcs ", "Set ", "Pl ", "V "
    };

    /// <summary>
    /// A short label for a pin. Redundant lead-in words are dropped ("Weapon Preset Fire Guns0" -> "Preset Fire Guns0"),
    /// and when it still does not fit the first and LAST words are kept ("Preset…Guns0"), because the end of Star
    /// Citizen action names is usually what tells them apart (Guns0/Guns2, Increase/Decrease, Fwd/Back).
    /// </summary>
    public static string ShortActionLabel(string? action, int maxChars = 16) {
        var text = (action ?? string.Empty).Trim();

        for (var pass = 0; pass < 2; pass++) {
            var stripped = false;
            foreach (var prefix in FillerPrefixes) {
                if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && text.Length > prefix.Length + 2) {
                    text = text[prefix.Length..];
                    stripped = true;
                    break;
                }
            }
            if (!stripped) {
                break;
            }
        }

        if (text.Length <= maxChars) {
            return text;
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 3) {
            var compact = words[0] + "…" + words[^1];
            if (compact.Length <= maxChars) {
                return compact;
            }
        }

        var cut = text.LastIndexOf(' ', maxChars);
        // Only cut at a word boundary if it keeps a meaningful amount of the label.
        var end = cut >= maxChars / 2 ? cut : maxChars - 1;
        return text[..end].TrimEnd() + "…";
    }
}
