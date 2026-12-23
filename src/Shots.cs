using DistantWorlds.Types;
using Stride.Core.Mathematics;

namespace DW2CinematicCam;

internal enum ShotKind
{
    /// <summary>Turns slowly around the object.</summary>
    Orbit,
    /// <summary>Stands before the object, which is to one side of the picture; barely drifts.</summary>
    Still,
    /// <summary>Stands at a point ahead of a moving ship and turns to watch it go by.</summary>
    Pass,
}

/// <summary>Where the camera is at each moment of a shot. Distances in radii of the object, angles in degrees, seconds.</summary>
internal static class Shots
{
    private const float ApproachTime = 5f;

    // Still: a hand on a tripod. The drift is a tenth of a degree a second.
    private const float StillPitchDrift = 1.2f, StillYawDrift = 2.2f, StillPeriod = 97f;
    private const float StillPushTime = 50f;

    // Pass: the ship takes about PassAhead seconds to reach the camera.
    private const float PassAhead = 8f, PassNearest = 7f, PassFarthest = 32f, PassAim = 0.7f;
    public const float PassSpeed = 4f;

    /// <summary>The way from the object to the camera, and how far.</summary>
    public static (Vector3 ToCamera, float Distance) Orbit(float time, float startYaw, Style style)
    {
        float yaw = startYaw + MathUtil.DegreesToRadians(style.Turn) * time;
        // There and back, slow at both ends.
        float way = 0.5f - 0.5f * MathF.Cos(MathF.PI * time / style.Half);
        float distance = MathUtil.Lerp(style.DistanceFrom, style.DistanceTo, way);
        distance *= MathUtil.Lerp(style.Approach, 1f, MathUtil.SmoothStep(MathUtil.Clamp(time / ApproachTime, 0f, 1f)));
        return (Way(yaw, MathUtil.DegreesToRadians(MathUtil.Lerp(style.PitchFrom, style.PitchTo, way))), distance);
    }

    public static (Vector3 ToCamera, float Distance) Still(float time, float startYaw, Style style)
    {
        time *= Options.Pace;
        float yaw = startYaw + MathUtil.DegreesToRadians(MathF.CopySign(StillYawDrift, style.Turn)) * Wave(time, StillPeriod);
        float pitch = MathUtil.DegreesToRadians(style.StillPitch + StillPitchDrift * Wave(time, StillPeriod * 0.7f));
        float push = MathUtil.SmoothStep(MathUtil.Clamp(time / StillPushTime, 0f, 1f));
        return (Way(yaw, pitch), style.StillDistance * (1f - style.StillPush * push));
    }

    /// <summary>
    /// Where the camera stands for a pass, from where the ship is now, in map units: ahead of it (the part that stays)
    /// and beside and above its way (the part the wheel changes).
    /// </summary>
    public static (Vector3 Ahead, Vector3 Aside) PassFrom(Vector3 heading, float speed, float radius, bool left, Style style)
    {
        heading.Y = 0f;
        heading.Normalize();
        var side = Vector3.Cross(heading, Vector3.UnitY) * (left ? -1f : 1f);
        float ahead = MathUtil.Clamp(speed * PassAhead, PassNearest * radius, PassFarthest * radius);
        return (heading * ahead, (side * style.PassSide + Vector3.UnitY * style.PassUp) * radius);
    }

    /// <summary>A little ahead of the ship, so that it has room in the picture to fly into.</summary>
    public static Vector3 PassLooksAt(Vector3 heading, float radius) => heading * (PassAim * radius);

    /// <summary>The shot is over when the ship is as far behind the camera as it came from, and some more.</summary>
    public static bool PassIsOver(Vector3 fromCamera, Vector3 heading, float ahead) => Vector3.Dot(fromCamera, heading) > ahead * 1.3f;

    /// <summary>The shots an object can have now, the most fitting first.</summary>
    public static ShotKind[] For(StellarObject item, bool inBattle)
    {
        var kinds = Fitting(item, inBattle).Where(IsOn).ToArray();
        return kinds.Length > 0 ? kinds : [Around];
    }

    private static bool IsOn(ShotKind kind) => kind switch { ShotKind.Orbit => Options.Orbit, ShotKind.Still => Options.Still, _ => Options.FlyBy };

    /// <summary>The one that fits anything.</summary>
    public static ShotKind Around => Options.Orbit || !Options.Still ? ShotKind.Orbit : ShotKind.Still;

    private static ShotKind[] Fitting(StellarObject item, bool inBattle) => item switch
    {
        Ship ship when !ship.IsBase && ship.IsHyperjumping() => [ShotKind.Orbit],
        Ship ship when !ship.IsBase && !inBattle && ship.Speed > PassSpeed => [ShotKind.Pass, ShotKind.Orbit, ShotKind.Still],
        Ship when inBattle => [ShotKind.Orbit, ShotKind.Still],
        _ => [ShotKind.Still, ShotKind.Orbit],
    };

    /// <summary>One by chance: the orbit comes most, and the kind just seen half as often.</summary>
    internal static ShotKind Any(ShotKind[] kinds, ShotKind last)
    {
        float Weight(ShotKind kind) => (kind switch { ShotKind.Orbit => 3f, ShotKind.Pass => 2.5f, _ => 2f }) * (kind == last ? 0.5f : 1f);
        float at = Random.Shared.NextSingle() * kinds.Sum(Weight);
        return kinds.FirstOrDefault(kind => (at -= Weight(kind)) < 0f, kinds[0]);
    }

    /// <summary>The next one in the list, to go through them all.</summary>
    internal static ShotKind Following(ShotKind[] kinds, ShotKind now) => kinds[(Array.IndexOf(kinds, now) + 1) % kinds.Length];

    private static Vector3 Way(float yaw, float pitch) =>
        new(MathF.Sin(yaw) * MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw) * MathF.Cos(pitch));

    private static float Wave(float time, float period) => MathF.Sin(MathUtil.TwoPi * time / period);
}
