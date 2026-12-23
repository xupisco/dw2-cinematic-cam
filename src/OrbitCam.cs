using System.Diagnostics;
using DistantWorlds.Types;
using DistantWorlds2;
using HarmonyLib;
using Stride.Core.Mathematics;
using Stride.Input;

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
        public float WarpTime;
        public Vector2 Aim; // where the object is in the picture of a still
        public string Seen;
        public bool Over, InBattle;
        public Style Style;
        public Vector3? Before; // from the object to the camera, in the shot before
        public float Worth = 1f;
        public float Radius, StartYaw, Time, PlaceTime, Closeness = 1f, WantedCloseness = 1f, OverviewHeight;
        // Where the camera was.
        public SceneRenderType Scene;
        public int X, Y;
        public float Height;
        public Vector3 Forward, Up;
        public bool WasLocked;
        public object Selected;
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
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(SetViewPrefix)),
            postfix: new HarmonyMethod(typeof(OrbitCam), nameof(SetViewPostfix)) { priority = Priority.Last });
        h.Patch(AccessTools.PropertyGetter(typeof(ScaledRenderer), nameof(ScaledRenderer.LockedOnItem)),
            postfix: new HarmonyMethod(typeof(OrbitCam), nameof(LockedPostfix)));
        h.Patch(AccessTools.Method(typeof(ScaledRenderer), nameof(ScaledRenderer.SetSelectedObject), new[] { typeof(StellarObject), typeof(bool) }),
            postfix: new HarmonyMethod(typeof(OrbitCam), nameof(SelectPostfix)));
        h.Patch(AccessTools.Method(typeof(InputSystem), nameof(InputSystem.HandleKeyPress)),
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(KeyPrefix)) { priority = Priority.First });
        h.Patch(AccessTools.Method(typeof(InputSystem), "HandleSpecialKeys"),
            prefix: new HarmonyMethod(typeof(OrbitCam), nameof(EscPrefix)) { priority = Priority.First });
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
        var item = DWRendererBase.SelectionPanel?.ItemAsStellarObject ?? DWRendererBase.SelectionPanel?.ItemAsFleet?.LeadShip;
        if (item is not { IsDestroyed: false })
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
            WasLocked = r.LockedOnItem != null, Selected = DWRendererBase.SelectionPanel?.Item,
        };
        dragFrom = null;
        director = null;
        shot = s;
        r.SetSelectedObject((StellarObject)null); // its circles and ranges would be in the picture
        Aim(s, item, Shots.Around);
        if (Options.StartAutomatic)
        {
            Automatic(s);
        }
    }

    /// <summary>A cut to an object, and the shot of it from the start.</summary>
    private static void Aim(Shot s, StellarObject item, ShotKind kind)
    {
        var r = s.Renderer;
        s.Item = item;
        s.Radius = Math.Max(1f, item.CollisionSphereRadius);
        s.InBattle = item is Ship { InBattle: true };
        s.PlaceTime = 0f;
        s.Before = null;
        r.CurrentCamera.SetDirection(s.Forward, s.Up); // the zoom keeps the direction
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
            + $"node sphere {node?.BSphere.Radius:0}, near {r.CurrentCamera.Near:0.##}, far {r.CurrentCamera.Far:0}; came from {s.Scene} at height {s.Height:0}, overview {s.OverviewHeight:0}. {s.Seen}; worth {s.Worth:0.0} shots");
    }

    /// <summary>A shot of the object on camera, from the start.</summary>
    private static void Frame(Shot s, ShotKind kind)
    {
        var item = s.Item;
        s.Kind = kind;
        // Inside a base, the picture is of the base; for a ship under way there is nothing to fly past yet.
        var around = item is Ship docked ? Places.BaseAround(docked, s.Galaxy) : null;
        s.Radius = Math.Max(1f, around?.CollisionSphereRadius ?? item.CollisionSphereRadius);
        if (around != null && kind == ShotKind.Pass)
        {
            s.Kind = kind = Shots.Around;
        }
        var solids = Places.SolidsAround(item, s.Galaxy);
        float lastTurn = s.Style.Turn;
        s.Style = Style.Any(item, lastTurn);
        s.Time = s.WarpTime = 0f;
        s.Over = false;
        s.Closeness = s.WantedCloseness;
        s.LastGap = Vector3.Zero;
        s.Gaps = s.Frames = 0;
        s.Shake = s.WorstShake = s.WorstFrame = 0;
        s.Heading = item is Ship { ReferenceFrame: { } frame } ? frame.Forward : s.Forward;
        s.Heading.Y = 0f;
        s.Heading = s.Heading.LengthSquared() > 1e-6f ? Vector3.Normalize(s.Heading) : Vector3.UnitZ;
        bool other = Random.Shared.Next(2) == 0;
        s.Aim = Vector2.Zero;
        s.Seen = "";
        var things = Things(s, solids);
        s.Worth = Director.Worth(things.Things);
        (float, Style) Start()
        {
            var style = Style.Any(item, lastTurn);
            return (MathF.Atan2(s.Heading.X, s.Heading.Z) + MathUtil.DegreesToRadians(style.FromBow), style);
        }
        if (kind == ShotKind.Orbit)
        {
            if (Picture.Orbit(things, Start, (yaw, style) => OrbitIsClear(s, yaw, style, solids), Options.SceneLength) is { } orbit)
            {
                (s.StartYaw, s.Style, s.Seen) = (orbit.Yaw, orbit.Style, orbit.Seen);
            }
            else
            {
                s.Kind = kind = ShotKind.Still; // no room to turn, as beside a base
            }
        }
        if (kind == ShotKind.Pass)
        {
            (s.Ahead, s.Aside) = Shots.PassFrom(s.Heading, ((Ship)item).Speed, s.Radius, other, s.Style);
            (s.FromX, s.FromY) = (item.GalaxyX, item.GalaxyY);
            if (!IsClear(solids, s.Ahead + s.Aside))
            {
                Frame(s, Shots.Around); // the camera would be inside a planet or a base
            }
        }
        else if (kind == ShotKind.Still)
        {
            var still = Picture.Still(things, () => Style.Any(item, lastTurn));
            if (still is { } best)
            {
                (s.StartYaw, s.Style, s.Aim, s.Seen) = (best.Yaw, best.Style, best.Aim, best.Seen);
            }
            else
            {
                s.StartYaw = Random.Shared.NextSingle() * MathUtil.TwoPi;
                for (int i = 0; i < 36 && Shots.Still(0f, s.StartYaw, s.Style) is var (way, far) && !IsClear(solids, way * (far * s.Radius * s.Closeness)); i++)
                {
                    s.StartYaw += MathUtil.DegreesToRadians(10f);
                }
            }
        }
    }

    /// <summary>What there is for the picture: the planets, the star's light, the ships.</summary>
    private static Picture.Around Things(Shot s, List<(Vector3 Way, float Room)> solids)
    {
        var star = s.Item.GetSystem(s.Galaxy)?.Star;
        Vector3? toSun = star != null && !ReferenceEquals(star, s.Item) && Places.Way(s.Item, star) is var way && way.LengthSquared() > 1f
            ? Vector3.Normalize(way) : null;
        var lens = s.Renderer.CurrentCamera.Projection;
        float aspect = lens.M11 > 0f && lens.M22 > 0f ? lens.M22 / lens.M11 : 16f / 9f;
        var ships = Places.Around(s.Item, s.Galaxy).Select(ship => Places.Way(s.Item, ship))
            .Where(w => w.Length() / s.Radius is > 0.01f and < 60f).ToList();
        return new Picture.Around(s.Radius, s.Heading, toSun, Places.GlobesAround(s.Item, s.Galaxy), solids, ships, aspect, s.Closeness)
        {
            Star = toSun != null ? (Places.Way(s.Item, star), Math.Max(1f, star.CollisionSphereRadius)) : null,
            IsGlobe = s.Item is Orb,
            Cities = Places.HasCities(s.Item, s.Galaxy),
            Before = s.Before,
        };
    }

    /// <summary>Whether a point, given from the object, is out of the planets, moons and bases there.</summary>
    internal static bool IsClear(List<(Vector3 Way, float Room)> solids, Vector3 point) => solids.All(o => (point - o.Way).Length() > o.Room);

    /// <summary>The first 40 seconds of an orbit, about a scene and a half.</summary>
    private static bool OrbitIsClear(Shot s, float startYaw, Style style, List<(Vector3 Way, float Room)> solids)
    {
        for (float t = 0f; solids.Count > 0 && t <= 40f; t += 2f)
        {
            var (toCamera, distance) = Shots.Orbit(t, startYaw, style);
            if (!IsClear(solids, toCamera * (distance * s.Radius * s.Closeness)))
            {
                return false;
            }
        }
        return true;
    }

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
        s.Before = s.Kind switch
        {
            ShotKind.Still => Shots.Still(s.Time, s.StartYaw, s.Style).ToCamera,
            ShotKind.Orbit => Shots.Orbit(s.Time, s.StartYaw, s.Style).ToCamera,
            _ => null,
        };
        Frame(s, kind);
        Log.Info($"{s.Kind} of the same one. {s.Seen}");
    }

    /// <summary>Down: the scene changes by itself, or not.</summary>
    public static void ToggleAuto()
    {
        if (shot is not { } s)
        {
            return;
        }
        if (director == null)
        {
            Automatic(s);
        }
        else
        {
            director = null;
        }
        s.Renderer.SetBriefMessage(director != null ? "Cinematic Cam: automatic" : "Cinematic Cam: manual", 2.5f);
        Log.Info(director != null ? "Automatic." : "Manual.");
    }

    private static void Automatic(Shot s)
    {
        director = new Director();
        director.Saw(s.Item, s.InBattle, Now);
        s.PlaceTime = nextLook = 0f; // a whole scene before the first change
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
            : Director.Decide(s.PlaceTime, Math.Min(s.Time, s.PlaceTime), s.Kind, s.Over, s.InBattle, Options.BattlesInterrupt && battles.Any(b => director.IsNew(b.Item, now)), others: true, s.Worth);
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
        Aim(s, place.Item, Shots.Any(Shots.For(place.Item, place.Rank == Places.Battle), s.Kind));
        s.InBattle |= place.Rank == Places.Battle;
        director?.Saw(place.Item, s.InBattle, Now);
        if (Options.ShowNames)
        {
            s.Renderer.SetBriefMessage($"{number}{place.Why}: {NameOf(place.Item)}", 3f);
        }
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
                Cut(s, Shots.Around); // the ship went by: go after it
            }
        }
        if (s.Item.IsDestroyed)
        {
            Stop("the object was destroyed", goBack: false);
        }
        else if (!ReferenceEquals(s.Renderer.LockedOnItem, s.Item))
        {
            Stop("the game took the view elsewhere", goBack: false, moved: true);
        }
    }

    /// <summary>The game follows what is selected; here nothing is.</summary>
    private static void SetViewPrefix(CameraInfo __instance, ref StellarObject lookatItem)
    {
        if (shot is { } s && ReferenceEquals(__instance, s.Renderer.CurrentCamera) && ReferenceEquals(s.Renderer.LockedOnItem, s.Item))
        {
            lookatItem = s.Item;
        }
    }

    /// <summary>The object on camera counts as locked without being selected.</summary>
    private static void LockedPostfix(ScaledRenderer __instance, ref StellarObject __result)
    {
        if (shot is { } s && ReferenceEquals(__instance, s.Renderer) && ReferenceEquals(s.Galaxy.LockViewSelectedObject, s.Item))
        {
            __result = s.Item;
        }
    }

    /// <summary>Selecting something, or nothing, releases the lock: the camera keeps it. Going to a place releases it by another way.</summary>
    private static void SelectPostfix(ScaledRenderer __instance)
    {
        if (shot is { Item: not null } s && ReferenceEquals(__instance, s.Renderer) && ReferenceEquals(Galaxy(__instance), s.Galaxy) && __instance.InMainView)
        {
            __instance.SetLockViewOnSelected(s.Item);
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
            s.Closeness *= MathF.Pow(s.WantedCloseness / s.Closeness, 1f - MathF.Exp(-step * WheelGlide));
            Place(__instance, s, step, originX, originZ, coordinateDivisor);
        }
        catch (Exception e)
        {
            Fail(e);
        }
    }

    /// <summary>
    /// Where the object is in the scene, as SetView works it out. Not from where the camera looks: that crosses the
    /// galaxy's plane at a grazing angle when the camera is low, and loses precision.
    /// </summary>
    private static Vector3 PlaceOf(StellarObject item, int originX, int originZ, float divisor)
    {
        var raw = item.GetPositionRaw();
        var at = Calculations.CalculateLocalCoordinatesFromGalaxy(originX, originZ, item.GalaxyX, item.GalaxyY);
        return new Vector3(at.X + (raw.X - (int)raw.X), raw.Y, at.Z + (raw.Z - (int)raw.Z)) / divisor;
    }

    private static void Place(CameraInfo camera, Shot s, float step, int originX, int originZ, float divisor)
    {
        s.Center = PlaceOf(s.Item, originX, originZ, divisor);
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
                float aspect = camera.Projection.M11 > 0f ? camera.Projection.M22 / camera.Projection.M11 : 16f / 9f;
                target += Picture.LooksAt(toCamera, distance * s.Radius * s.Closeness / divisor, s.Aim, aspect);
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

    /// <summary>
    /// Going back takes the view and the selection from before. If not, the camera stays where it is, or where the game
    /// just took it (moved), seen from the player's angle again.
    /// </summary>
    private static void Stop(string why, bool goBack, bool moved = false)
    {
        var s = shot;
        shot = null;
        director = null;
        var r = s.Renderer;
        var camera = r.CurrentCamera;
        if (!moved)
        {
            r.SetLockViewOnSelected(null);
        }
        if (goBack)
        {
            Reselect(s);
            camera.SetDirection(s.Forward, s.Up); // SetZoomView keeps the camera's direction
            r.SetZoomView(s.X, s.Y, camera, s.Scene, s.Height);
            r.TargetViewPosition = Vector3.Zero;
            r.AllowScreenPanningZooming = true;
            r.TriggerRefreshSystemSummary();
        }
        else
        {
            var center = moved ? LooksAt(camera) : s.Center;
            center.Y = 0f;
            float height = moved || r.SceneRenderType != SceneRenderType.Location ? HeightOf(r) : s.OverviewHeight;
            height /= r.CurrentGraphicsNodes.CoordinateDivisor;
            camera.SetDirection(s.Forward, s.Up);
            camera.SetPosition(center + s.Forward * (height / Math.Min(s.Forward.Y, -0.01f)));
        }
        LogShot(s);
        Log.Info($"Stopped by {why}.");
    }

    /// <summary>What was selected before, unless the player selected something else meanwhile.</summary>
    private static void Reselect(Shot s)
    {
        if (DWRendererBase.SelectionPanel?.Item != null)
        {
            return;
        }
        if (s.Selected is StellarObject { IsDestroyed: false } item)
        {
            s.Renderer.SetSelectedObject(item);
            if (s.WasLocked)
            {
                s.Renderer.SetLockViewOnSelected(item);
            }
        }
        else if (s.Selected is Fleet { LeadShip: { } lead } fleet)
        {
            s.Renderer.SetSelectedObject(fleet);
            if (s.WasLocked)
            {
                s.Renderer.SetLockViewOnSelected(lead);
            }
        }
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

    /// <summary>Esc ends the camera, as the hotkey does, and the game's menu stays closed.</summary>
    private static bool EscPrefix(InputManager inputManager, Keys key, ref bool __result)
    {
        if (shot == null || key != Keys.Escape || !inputManager.IsKeyPressed(key))
        {
            return true;
        }
        Guard(() => Stop("Esc", goBack: true));
        __result = true;
        return false;
    }

    private const float WheelGlide = 5f; // per second: most of the way in half a second

    /// <summary>The wheel moves the camera closer or farther along the shot, gliding there.</summary>
    private static bool WheelPrefix(float mouseWheelDelta)
    {
        if (shot is not { } s)
        {
            return true;
        }
        s.WantedCloseness = MathUtil.Clamp(s.WantedCloseness * MathF.Pow(0.88f, mouseWheelDelta / 240f), 0.45f, 5f);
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
