using DistantWorlds2;
using HarmonyLib;
using Stride.Engine;
using Stride.Rendering;

namespace DW2CinematicCam;

/// <summary>
/// Keeps the engine exhausts on one shader while they are drawn. DWRendererBase.DrawEngineExhaust sets the pipeline
/// first and asks for the shader after (EffectHelper.ObtainEffectEngineExhaust), and Refreshed Visual Effects
/// (1.0.46) puts its own shader in from that second call, once, when it is ready: that frame has the old pipeline with
/// the new shader, and the game ends with "Unable to cast object of type Texture to type SamplerState" (2026-12-22).
/// Harmless with no engine in the picture, as when zooming in little by little; the camera goes from the galaxy
/// straight to a busy planet. Here the swap is asked for before the drawing starts, and waits for the next frame if it
/// comes in the middle. Changes nothing without that mod.
/// </summary>
internal static class ExhaustGuard
{
    private static readonly AccessTools.FieldRef<EffectInstance> Current =
        AccessTools.StaticFieldRefAccess<EffectInstance>(AccessTools.Field(typeof(EffectHelper), "_EngineExhaustEffect"));

    private static readonly AccessTools.FieldRef<DWRendererBase, Game> GameOf = AccessTools.FieldRefAccess<DWRendererBase, Game>("_Game");

    private static EffectInstance drawing;

    public static void Install(Harmony h)
    {
        var draw = AccessTools.Method(typeof(DWRendererBase), "DrawEngineExhaust");
        h.Patch(draw, prefix: new HarmonyMethod(typeof(ExhaustGuard), nameof(AskFirst)) { priority = Priority.First });
        h.Patch(draw, prefix: new HarmonyMethod(typeof(ExhaustGuard), nameof(Hold)) { priority = Priority.Last },
            finalizer: new HarmonyMethod(typeof(ExhaustGuard), nameof(LetGo)));
        h.Patch(AccessTools.Method(typeof(EffectHelper), "ObtainEffectEngineExhaust"),
            prefix: new HarmonyMethod(typeof(ExhaustGuard), nameof(Held)) { priority = Priority.First });
    }

    private static void AskFirst(DWRendererBase __instance)
    {
        drawing = null;
        EffectHelper.ObtainEffectEngineExhaust(GameOf(__instance));
    }

    private static void Hold() => drawing = Current();

    private static void LetGo() => drawing = null;

    private static bool Held(ref EffectInstance __result)
    {
        if (drawing == null)
        {
            return true;
        }
        __result = drawing;
        return false;
    }
}
