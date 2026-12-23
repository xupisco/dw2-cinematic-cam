using DistantWorlds2;
using HarmonyLib;
using Stride.Input;

namespace DW2CinematicCam;

/// <summary>Entry point for the game's own mod loader (mod.json mainClass).</summary>
public class Mod
{
    public Mod(DWGame game) => Core.Init("game mod loader");
}

/// <summary>Entry point for the DW2 Mod Launcher.</summary>
public static class Entry
{
    public static void InitWithOptions(string json)
    {
        Core.Init("mod launcher");
        try
        {
            Options.Read(json);
            Log.Info("Settings: " + Options.Summary + ".");
        }
        catch (Exception e)
        {
            Log.Error("Settings not read: " + e.Message);
        }
    }

    public static void Init() => Core.Init("mod launcher");
}

internal static class Core
{
    private static bool initialized;

    public static void Init(string via)
    {
        if (initialized)
        {
            return;
        }
        initialized = true;
        string gameDir = Path.GetDirectoryName(typeof(DWGame).Assembly.Location) ?? AppContext.BaseDirectory;
        string outDir = Path.Combine(gameDir, "data", "Logs", "DW2CinematicCam");
        Directory.CreateDirectory(outDir);
        Log.Start(Path.Combine(outDir, "DW2CinematicCam.log"));
        Log.Info($"Cinematic Cam {typeof(Core).Assembly.GetName().Version} starting (via {via}).");
        try
        {
            var h = new Harmony("dw2cinematiccam");
            OrbitCam.Install(h);
            h.Patch(AccessTools.Method(typeof(DWGame), "Update"), postfix: new HarmonyMethod(typeof(Core), nameof(UpdatePostfix)));
            h.Patch(AccessTools.Method(typeof(DWGame), "Draw"), postfix: new HarmonyMethod(typeof(Core), nameof(DrawPostfix)));
            try
            {
                ExhaustGuard.Install(h);
            }
            catch (Exception e)
            {
                Log.Warn("Engine exhaust guard not installed: " + e.Message);
            }
            Log.Info("Installed. Ctrl+Alt+C with something selected starts and stops the camera, and Esc stops it; Left and Right change places, Up the angle, Down turns the automatic change on and off.");
        }
        catch (Exception e)
        {
            Log.Error("Failed to install: " + e);
        }
    }

    private static void UpdatePostfix(DWGame __instance)
    {
        try
        {
            var input = __instance.Input;
            if (input is { HasKeyboard: true } && input.IsKeyPressed(Keys.C)
                && (input.IsKeyDown(Keys.LeftCtrl) || input.IsKeyDown(Keys.RightCtrl))
                && (input.IsKeyDown(Keys.LeftAlt) || input.IsKeyDown(Keys.RightAlt)))
            {
                OrbitCam.Toggle(__instance);
            }
            if (OrbitCam.Active && input is { HasKeyboard: true })
            {
                if (input.IsKeyPressed(Keys.Right))
                {
                    OrbitCam.Step(1);
                }
                else if (input.IsKeyPressed(Keys.Left))
                {
                    OrbitCam.Step(-1);
                }
                else if (input.IsKeyPressed(Keys.Up))
                {
                    OrbitCam.NextAngle();
                }
                else if (input.IsKeyPressed(Keys.Down))
                {
                    OrbitCam.ToggleAuto();
                }
            }
            OrbitCam.Tick(__instance);
        }
        catch (Exception e)
        {
            OrbitCam.Fail(e);
        }
    }

    public static bool ArrowDown() => (DistantWorlds.Types.Galaxy.Game as DWGame)?.Input is { HasKeyboard: true } input
        && (input.IsKeyDown(Keys.Left) || input.IsKeyDown(Keys.Right) || input.IsKeyDown(Keys.Up) || input.IsKeyDown(Keys.Down));

    private static void DrawPostfix() => OrbitCam.Measure();
}
