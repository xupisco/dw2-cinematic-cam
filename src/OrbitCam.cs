using System.Diagnostics;
using DistantWorlds.Types;
using DistantWorlds2;
using HarmonyLib;
using Stride.Core.Mathematics;

namespace DW2CinematicCam;

/// <summary>
/// Films an object: the shots are in Shots, the choice of places in Places and Director. The game does the following: with the view locked on the selected object
/// (Galaxy.LockViewSelectedObject), ScaledRenderer.Update puts the camera over it every frame with
/// CameraInfo.SetView(item, originX, originZ, divisor), hyperjumps included, keeping the camera's direction and
/// height. We run right after that call and place the camera where the shot wants it instead. Read from
/// the method bodies, 2026-12-22. The trip there and back is a cut, by the game's own ZoomToItem and SetZoomView.
/// </summary>
internal static class OrbitCam
{
    private const float WarpHold = 2.5f, WarpFar = 200000f;

    private const int DragPixels = 6;

    private sealed class Shot
    {
        public ScaledRenderer Renderer;
        public Galaxy Galaxy;
        public StellarObject Item;
        public ShotKind Kind;
        public Vector3 Heading, Ahead, Aside; // of a pass
        public int FromX, FromY;
        public float WarpTime, Side;
        public bool Over, InBattle;
        public Style Style;
        public float Radius, StartYaw, Time, PlaceTime, Closeness = 1f, OverviewHeight;
        // Where the camera was.
        public SceneRenderType Scene;
        public int X, Y;
        public float Height;
        public Vector3 Forward, Up;
        public bool WasLocked;
        // Measures, for the log.
        public Vector3 Center, LastGap;
        public int Frames, Gaps;
        public double Shake, WorstShake, WorstFrame;
    }

    private static readonly AccessTools.FieldRef<ScaledRenderer, SceneViewMode> ModeRef =
        AccessTools.FieldRefAccess<ScaledRenderer, SceneViewMode>("_ViewMode");

    /// <summary>The game's keys that take the camera: they end the shot before doing their job.</summary>
    private static readonly HashSet<GameTaskType> cameraKeys = Enum.GetValues<GameTaskType>()
        .Where(t => t.ToString() is var n && n.StartsWith("UI_")
            && (n.Contains("Zoom") || n.Contains("Move") || n.Contains("Rotate") || n.Contains("Camera") || n.Contains("Cycle")
                || n.Contains("Goto") || n.Contains("LockView")) && t != GameTaskType.UI_CycleUILevel)
        .ToHashSet();

    private static readonly Stopwatch clock = new();
    private static Shot shot;
    private static Point? dragFrom;
    private static Director director; // set while the scene changes by itself
    private static float nextLook;
    private static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public static bool Active => shot != null;

    public static void Install(Harmony h)
    {
        h.Patch(AccessTools.Method(typeof(CameraInfo), nameof(CameraInfo.SetView),
                new[] { typeof(StellarObject), typeof(int), typeof(int), typeof(float) }),
            postfix: new HarmonyMethod(typeof(OrbitCam), nameof(SetViewPostfix)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(typeof(InputSystem), nameof(InputSystem.HandleKeyPress)),
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(KeyPrefix)) { priority = Priority.First });
        h.Patch(AccessTools.Method(typeof(ScaledRenderer), nameof(ScaledRenderer.DoScrollWheel)),
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(WheelPrefix)));
        h.Patch(AccessTools.Method(typeof(ScaledRenderer), nameof(ScaledRenderer.DoMouseHeldDown)),
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(HeldPrefix)));
    }

    public static void Toggle(DWGame game)
    {
        if (shot != null)
        {
            Stop("the hotkey", goBack: true);
        }
        else
        {
            Start(game);
        }
    }

    private static void Start(DWGame game)
    {
        if (game.Renderer is not ScaledRenderer r || !r.InMainView || r.SceneRenderType > SceneRenderType.Galaxy)
        {
            return;
        }
        if (r.CockpitModeEnabled || ModeRef(r) is SceneViewMode.Trailing or SceneViewMode.Cockpit)
        {
            r.SetBriefMessage("Cinematic Cam: leave the ship's own camera first", 2.5f);
            return;
        }
        var item = DWRendererBase.SelectionPanel?.ItemAsStellarObject;
        bool chosen = item is { IsDestroyed: false };
        if (!chosen)
        {
            item = Places.Of(r.PlayerEmpire, Galaxy(r)).FirstOrDefault().Item;
        }
        if (item == null)
        {
            r.SetBriefMessage("Cinematic Cam: nothing to show yet", 2.5f);
            return;
        }
        r.GetViewData(out var scene, out _, out var forward, out var up, out int x, out int y, out _);
        var s = new Shot
        {
            Renderer = r, Galaxy = Galaxy(r), Scene = scene, X = x, Y = y, Height = HeightOf(r), Forward = forward, Up = up,
            WasLocked = ReferenceEquals(r.LockedOnItem, item),
        };
        dragFrom = null;
        director = null;
        shot = s;
        Aim(s, item, ShotKind.Orbit, select: !chosen);
    }

    /// <summary>A cut to an object, and the shot of it from the start.</summary>
    private static void Aim(Shot s, StellarObject item, ShotKind kind, bool select)
    {
        var r = s.Renderer;
        s.Item = item;
        s.Radius = Math.Max(1f, item.CollisionSphereRadius);
        s.InBattle = item is Ship { InBattle: true };
        s.PlaceTime = 0f;
        r.CurrentCamera.SetDirection(s.Forward, s.Up); // the zoom keeps the direction
        if (select)
        {
            r.SetSelectedObject(item); // the lock only holds on the selected object
        }
        r.ZoomToItem(item, null, 0f, 0f);
        s.OverviewHeight = HeightOf(r);
        r.SetLockViewOnSelected(item);
        r.TargetViewPosition = Vector3.Zero;
        r.AllowScreenPanningZooming = true;
        r.TriggerRefreshSystemSummary();
        Frame(s, kind);
        clock.Restart();
        var node = r.CurrentGraphicsNodes?.GetNodeForItem(item);
        Log.Info($"{s.Kind} of {item.GetType().Name} \"{NameOf(item)}\": radius {s.Radius:0}, display size {(item as Ship)?.Summary?.DisplaySize:0}, "
            + $"node sphere {node?.BSphere.Radius:0}, near {r.CurrentCamera.Near:0.##}, far {r.CurrentCamera.Far:0}; came from {s.Scene} at height {s.Height:0}, overview {s.OverviewHeight:0}.");
    }

    /// <summary>A shot of the object on camera, from the start.</summary>
    private static void Frame(Shot s, ShotKind kind)
    {
        var item = s.Item;
        s.Kind = kind;
        s.Style = Style.Any(item, s.Style.Turn);
        s.Time = s.WarpTime = 0f;
        s.Over = false;
        s.LastGap = Vector3.Zero;
        s.Gaps = s.Frames = 0;
        s.Shake = s.WorstShake = s.WorstFrame = 0;
        s.Heading = item is Ship { ReferenceFrame: { } frame } ? frame.Forward : s.Forward;
        s.Heading.Y = 0f;
        s.Heading = s.Heading.LengthSquared() > 1e-6f ? Vector3.Normalize(s.Heading) : Vector3.UnitZ;
        bool other = Random.Shared.Next(2) == 0;
        s.Side = other ? -1f : 1f;
        s.StartYaw = MathF.Atan2(s.Heading.X, s.Heading.Z) + MathUtil.DegreesToRadians(s.Style.FromBow);
        if (kind == ShotKind.Pass)
        {
            (s.Ahead, s.Aside) = Shots.PassFrom(s.Heading, ((Ship)item).Speed, s.Radius, other, s.Style);
            (s.FromX, s.FromY) = (item.GalaxyX, item.GalaxyY);
            if (!IsClear(s, s.Ahead + s.Aside))
            {
                s.Kind = ShotKind.Orbit; // the camera would be inside a planet
            }
        }
        else if (kind == ShotKind.Still)
        {
            s.StartYaw = StillYaw(s);
        }
    }

    /// <summary>With most of the ships around behind the object, so that they are in the picture, and not inside a planet.</summary>
    private static float StillYaw(Shot s)
    {
        var item = s.Item;
        var crowd = Vector3.Zero;
        foreach (var ship in Places.Around(item, s.Galaxy))
        {
            var way = new Vector3(item.GalaxyX - ship.GalaxyX, 0f, item.GalaxyY - ship.GalaxyY); // the picture's axes point the other way
            float far = way.Length() / s.Radius;
            if (far is > 0.01f and < 60f)
            {
                crowd += way / (far * s.Radius) / (1f + far * 0.1f);
            }
        }
        float yaw = crowd.Length() > 0.5f
            ? MathF.Atan2(-crowd.X, -crowd.Z) + MathUtil.DegreesToRadians(15f) * s.Side
            : Random.Shared.NextSingle() * MathUtil.TwoPi;
        for (int i = 0; i < 9; i++)
        {
            var (toCamera, distance) = Shots.Still(0f, yaw, s.Style);
            if (IsClear(s, toCamera * (distance * s.Radius * s.Closeness)))
            {
                break;
            }
            yaw += MathUtil.DegreesToRadians(40f);
        }
        return yaw;
    }

    /// <summary>Whether a point, given from the object, is out of the planets and moons there.</summary>
    private static bool IsClear(Shot s, Vector3 point) => Places.OrbsAround(s.Item, s.Galaxy).All(orb =>
        (point - new Vector3(s.Item.GalaxyX - orb.GalaxyX, 0f, s.Item.GalaxyY - orb.GalaxyY)).Length() > orb.CollisionSphereRadius * 1.3f);

    /// <summary>Up: another angle of the same object.</summary>
    public static void NextAngle()
    {
        if (shot is { } s)
        {
            Cut(s, Shots.Following(Shots.For(s.Item, s.InBattle), s.Kind));
        }
    }

    private static void Cut(Shot s, ShotKind kind)
    {
        LogShot(s);
        Frame(s, kind);
        Log.Info($"{s.Kind} of the same one.");
    }

    /// <summary>Down: the scene changes by itself, or not.</summary>
    public static void ToggleAuto()
    {
        if (shot is not { } s)
        {
            return;
        }
        director = director == null ? new Director() : null;
        director?.Saw(s.Item, s.InBattle, Now);
        s.PlaceTime = 0f;
        nextLook = 0f;
        s.Renderer.SetBriefMessage(director != null ? "Cinematic Cam: automatic" : "Cinematic Cam: manual", 2.5f);
        Log.Info(director != null ? "Automatic." : "Manual.");
    }

    /// <summary>Automatic: looks around once a second.</summary>
    private static void Direct(Shot s)
    {
        if (s.PlaceTime < nextLook && !s.Over && !s.Item.IsDestroyed)
        {
            return;
        }
        nextLook = s.PlaceTime + 1f;
        double now = Now;
        var battles = Places.Battles(s.Renderer.PlayerEmpire);
        s.InBattle = !s.Item.IsDestroyed && battles.Any(b => b.Item.LocationId == s.Item.LocationId);
        director.Saw(s.Item, s.InBattle, now);
        var act = s.Item.IsDestroyed ? Director.Act.Cut
            : Director.Decide(s.PlaceTime, s.Time, s.Kind, s.Over, s.InBattle, battles.Any(b => director.IsNew(b.Item, now)), others: true);
        if (act == Director.Act.Cut)
        {
            if (director.Next(Places.Of(s.Renderer.PlayerEmpire, s.Galaxy), s.Item, now) is { } place)
            {
                GoTo(s, place, "");
                return;
            }
            if (s.Item.IsDestroyed)
            {
                return; // Tick ends it
            }
            act = Director.Act.Angle; // nowhere else to go
        }
        if (act == Director.Act.Angle)
        {
            Cut(s, Shots.Following(Shots.For(s.Item, s.InBattle), s.Kind));
        }
    }

    private static void GoTo(Shot s, Places.Place place, string number)
    {
        LogShot(s);
        nextLook = 0f;
        Aim(s, place.Item, Shots.Other(Shots.For(place.Item, place.Rank == Places.Battle), s.Kind), select: true);
        s.InBattle |= place.Rank == Places.Battle;
        director?.Saw(place.Item, s.InBattle, Now);
        s.Renderer.SetBriefMessage($"{number}{place.Why}: {NameOf(place.Item)}", 3f);
    }

    /// <summary>Left and Right: the next place of interest, or the one before.</summary>
    public static void Step(int step)
    {
        if (shot is not { } s)
        {
            return;
        }
        var places = Places.Of(s.Renderer.PlayerEmpire, s.Galaxy);
        int to = Places.Next(places.Count, places.FindIndex(p => ReferenceEquals(p.Item, s.Item)), step);
        if (to < 0 || ReferenceEquals(places[to].Item, s.Item))
        {
            return;
        }
        GoTo(s, places[to], $"{to + 1}/{places.Count}  ");
    }

    private static string NameOf(StellarObject item) => (item as IDrawableSummary)?.Name;

    /// <summary>Every frame, after the game's update.</summary>
    public static void Tick(DWGame game)
    {
        if (shot is not { } s)
        {
            return;
        }
        if (!ReferenceEquals(game.Renderer, s.Renderer) || !s.Renderer.InMainView || !ReferenceEquals(Galaxy(s.Renderer), s.Galaxy))
        {
            shot = null; // the menu, or another game: that camera is gone
            Log.Info("Ended: the map was closed.");
            return;
        }
        if (s.Item.IsDestroyed || ReferenceEquals(s.Renderer.LockedOnItem, s.Item))
        {
            if (director != null)
            {
                Direct(s);
            }
            else if (s.Over && !s.Item.IsDestroyed)
            {
                Cut(s, ShotKind.Orbit); // the ship went by: go after it
            }
        }
        if (s.Item.IsDestroyed)
        {
            Stop("the object was destroyed", goBack: false);
        }
        else if (!ReferenceEquals(s.Renderer.LockedOnItem, s.Item))
        {
            Stop("the game let the object go", goBack: false);
        }
    }

    private static void SetViewPostfix(CameraInfo __instance, StellarObject lookatItem, int originX, int originZ, float coordinateDivisor)
    {
        if (shot is not { } s || !ReferenceEquals(lookatItem, s.Item) || !ReferenceEquals(__instance, s.Renderer.CurrentCamera))
        {
            return;
        }
        try
        {
            double dt = clock.Elapsed.TotalSeconds;
            clock.Restart();
            if (s.Frames++ > 5)
            {
                s.WorstFrame = Math.Max(s.WorstFrame, dt);
            }
            float step = (float)Math.Min(dt, 0.1); // a hitch (autosave) does not jump the camera
            s.Time += step;
            s.PlaceTime += step;
            Place(__instance, s, step, originX, originZ, coordinateDivisor);
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    /// <summary>The game just centered the object: the point it looks at on the plane is the object's place.</summary>
    private static void Place(CameraInfo camera, Shot s, float step, int originX, int originZ, float divisor)
    {
        s.Center = LooksAt(camera);
        s.Center.Y = s.Item.GetPositionRaw().Y / divisor;
        var target = s.Center;
        Vector3 position;
        if (s.Kind == ShotKind.Pass)
        {
            var stand = s.Ahead + s.Aside * s.Closeness;
            position = new Vector3((originX - s.FromX + stand.X) / divisor, stand.Y / divisor + s.Center.Y, (originZ - s.FromY + stand.Z) / divisor);
            if (((Ship)s.Item).IsHyperjumping())
            {
                // It jumped away: the camera stays a moment looking where it went.
                s.WarpTime += step;
                s.Over |= s.WarpTime > WarpHold || (target - position).Length() * divisor > WarpFar;
            }
            s.Over |= Shots.PassIsOver((target - position) * divisor, s.Heading, s.Ahead.Length());
            target += Shots.PassLooksAt(s.Heading, s.Radius) / divisor;
        }
        else
        {
            var (toCamera, distance) = s.Kind == ShotKind.Still ? Shots.Still(s.Time, s.StartYaw, s.Style) : Shots.Orbit(s.Time, s.StartYaw, s.Style);
            position = s.Center + toCamera * (distance * s.Radius * s.Closeness / divisor);
            if (s.Kind == ShotKind.Still)
            {
                target += Vector3.Normalize(Vector3.Cross(toCamera, Vector3.UnitY)) * (s.Side * Shots.StillAside * s.Radius * s.Closeness / divisor);
            }
        }
        var forward = Vector3.Normalize(target - position);
        camera.SetDirection(forward, UpFor(forward));
        camera.SetPosition(position);
    }

    private static Vector3 UpFor(Vector3 forward) => Vector3.Normalize(Vector3.Cross(Vector3.Cross(forward, Vector3.UnitY), forward));

    private static Vector3 LooksAt(CameraInfo camera)
    {
        var forward = camera.Forward;
        return forward.Y < -0.001f ? camera.ViewPosition - forward * (camera.ViewPosition.Y / forward.Y) : camera.ViewPosition;
    }

    private static void Stop(string why, bool goBack)
    {
        var s = shot;
        shot = null;
        var r = s.Renderer;
        if (goBack || !s.WasLocked)
        {
            if (ReferenceEquals(r.LockedOnItem, s.Item) && !s.WasLocked)
            {
                r.SetLockViewOnSelected(null);
            }
        }
        var camera = r.CurrentCamera;
        if (goBack)
        {
            camera.SetDirection(s.Forward, s.Up); // SetZoomView keeps the camera's direction
            r.SetZoomView(s.X, s.Y, camera, s.Scene, s.Height);
            r.TargetViewPosition = Vector3.Zero;
            r.AllowScreenPanningZooming = true;
            r.TriggerRefreshSystemSummary();
        }
        else
        {
            // Stays where it is, seen from the player's angle again.
            var center = s.Center;
            center.Y = 0f;
            float height = r.SceneRenderType == SceneRenderType.Location ? s.OverviewHeight : HeightOf(r);
            height /= r.CurrentGraphicsNodes.CoordinateDivisor;
            camera.SetDirection(s.Forward, s.Up);
            camera.SetPosition(center + s.Forward * (height / Math.Min(s.Forward.Y, -0.01f)));
        }
        LogShot(s);
        Log.Info($"Stopped by {why}.");
    }

    private static void LogShot(Shot s) =>
        Log.Info($"{s.Kind}: {s.Time:0.0} s, {s.Frames} frames ({s.Frames / Math.Max(s.Time, 0.01f):0} per second, worst {s.WorstFrame * 1000:0} ms). Shake of the object on screen: {(s.Gaps == 0 ? 0 : s.Shake / s.Gaps):0.00} px on average, {s.WorstShake:0.0} at worst; closeness {s.Closeness:0.00}.");

    public static void Fail(Exception e)
    {
        shot = null;
        Log.Error("Camera turned off: " + e);
    }

    /// <summary>After each picture: how much the drawn model moved against the point the camera follows, in pixels.</summary>
    public static void Measure()
    {
        if (shot is not { Frames: > 5 } s)
        {
            return;
        }
        try
        {
            var node = s.Renderer.CurrentGraphicsNodes?.GetNodeForItem(s.Item);
            if (node == null)
            {
                return;
            }
            var camera = s.Renderer.CurrentCamera;
            var gap = node.DrawPosition - s.Center;
            float distance = Math.Max(1f, (camera.ViewPosition - s.Center).Length());
            double pixels = (gap - s.LastGap).Length() / distance * camera.Projection.M22 * s.Renderer.ViewSize.Y * 0.5;
            s.LastGap = gap;
            if (s.Gaps++ > 0)
            {
                s.Shake += pixels;
                s.WorstShake = Math.Max(s.WorstShake, pixels);
            }
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private static bool KeyPrefix(KeyMapping keyMapping)
    {
        if (shot == null || keyMapping == null || !cameraKeys.Contains(keyMapping.TaskType))
        {
            return true;
        }
        if (Core.ArrowDown())
        {
            return false; // the arrows change places here, whatever the game has on them
        }
        Guard(() => Stop($"the key of {keyMapping.TaskType}", goBack: false));
        return true;
    }

    /// <summary>The wheel moves the camera closer or farther along the shot.</summary>
    private static bool WheelPrefix(float mouseWheelDelta)
    {
        if (shot is not { } s)
        {
            return true;
        }
        s.Closeness = MathUtil.Clamp(s.Closeness * MathF.Pow(0.88f, mouseWheelDelta / 240f), 0.45f, 5f);
        return false;
    }

    private static void HeldPrefix(Point mousePoint, bool isLeftButtonDown)
    {
        if (shot == null || !isLeftButtonDown)
        {
            dragFrom = null;
            return;
        }
        dragFrom ??= mousePoint;
        if (Math.Abs(mousePoint.X - dragFrom.Value.X) > DragPixels || Math.Abs(mousePoint.Y - dragFrom.Value.Y) > DragPixels)
        {
            Guard(() => Stop("dragging the map", goBack: false));
        }
    }

    private static void Guard(Action act)
    {
        try
        {
            act();
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    private static readonly AccessTools.FieldRef<ScaledRenderer, Galaxy> GalaxyRef = AccessTools.FieldRefAccess<ScaledRenderer, Galaxy>("_Galaxy");

    private static Galaxy Galaxy(ScaledRenderer r) => GalaxyRef(r);

    /// <summary>The camera's height over the galaxy's plane, in the same unit in every scene.</summary>
    private static float HeightOf(ScaledRenderer r) => r.CurrentCamera.ViewPosition.Y * r.CurrentGraphicsNodes.CoordinateDivisor;
}
