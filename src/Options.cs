using System.Globalization;
using System.Text.Json;

namespace DW2CinematicCam;

/// <summary>The launcher's settings (settings.schema.json, with the same defaults).</summary>
internal static class Options
{
    public static bool StartAutomatic = true, BattlesInterrupt = true, ShowNames = true;
    public static bool Orbit = true, Still = true, FlyBy = true;
    public static bool Battles = true, Messages = true, Fleets = true, WorkingShips = true, Colonies = true, Spaceports = true;
    public static float SceneLength = 25f;

    /// <summary>Of every movement: how far it gets in the same time.</summary>
    public static float Pace = 1f;

    public static void Read(string json)
    {
        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        var root = doc.RootElement;
        bool Is(string key, bool otherwise) => !root.TryGetProperty(key, out var v) ? otherwise
            : v.ValueKind == JsonValueKind.String ? (bool.TryParse(v.GetString(), out bool b) ? b : otherwise)
            : v.ValueKind == JsonValueKind.True || (v.ValueKind != JsonValueKind.False && otherwise);

        StartAutomatic = Is("StartAutomatic", true);
        BattlesInterrupt = Is("BattlesInterrupt", true);
        ShowNames = Is("ShowNames", true);
        Orbit = Is("Orbit", true);
        Still = Is("Still", true);
        FlyBy = Is("FlyBy", true);
        Battles = Is("Battles", true);
        Messages = Is("Messages", true);
        Fleets = Is("Fleets", true);
        WorkingShips = Is("WorkingShips", true);
        Colonies = Is("Colonies", true);
        Spaceports = Is("Spaceports", true);
        SceneLength = 25f;
        if (root.TryGetProperty("SceneLength", out var length) && float.TryParse(length.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds))
        {
            SceneLength = Math.Clamp(seconds, 10f, 120f);
        }
        Pace = root.TryGetProperty("Movement", out var pace) ? pace.ToString() switch { "Calm" => 0.6f, "Fast" => 1.7f, _ => 1f } : 1f;
    }

    public static string Summary => $"automatic {StartAutomatic}, scenes of {SceneLength:0} s, pace {Pace:0.0}, orbit {Orbit}, still {Still}, fly-by {FlyBy}, "
        + $"battles {Battles} (interrupt {BattlesInterrupt}), messages {Messages}, fleets {Fleets}, working ships {WorkingShips}, "
        + $"colonies {Colonies}, spaceports {Spaceports}, names {ShowNames}";
}
