using DistantWorlds.Types;
using Stride.Core.Mathematics;

namespace DW2CinematicCam;

/// <summary>
/// Chooses how a shot is composed: many angles are tried, each picture gets a mark, and one of the best is taken.
/// What counts: a planet or moon behind the object, whole or as a backdrop but not cut in half by chance; the light of
/// the system's star from the side, or from behind now and then; the ships around; the object a third of the way
/// across the picture, looking into it. With the light from behind, the star itself in the picture, better if it peeks
/// from the edge of a planet. Vectors in the picture's axes, from the object.
/// </summary>
internal static class Picture
{
    private static readonly float HalfHeight = MathF.Tan(MathUtil.DegreesToRadians(22.5f)); // the game's lens, 45 degrees
    private const int Tries = 90, TriesOrbit = 60, Rows = 14, Columns = 24;
    private const float Third = 0.34f, LeastDown = 2.5f;

    internal enum Light { Side, Behind }

    /// <summary>What there is around the object.</summary>
    internal sealed record Around(float Radius, Vector3 Heading, Vector3? ToSun, List<(Vector3 Way, float Radius)> Globes,
        List<(Vector3 Way, float Room)> Solids, List<Vector3> Ships, float Aspect, float Closeness)
    {
        /// <summary>The system's star: the game draws it in close views too, where it is and with its real size.</summary>
        public (Vector3 Way, float Radius)? Star { get; init; }

        /// <summary>The object is a planet or a moon, and hides what is behind it.</summary>
        public bool IsGlobe { get; init; }

        /// <summary>Where the camera was in the shot before, of the same object: the next one is from somewhere else.</summary>
        public Vector3? Before { get; init; }

        /// <summary>How much there is to see: the ships around, the planets and moons that are not just dots, cities.</summary>
        public int Things => Ships.Count + (Cities ? 2 : 0) + 3 * Globes.Count(g => g.Radius > 0.05f * g.Way.Length());

        /// <summary>A planet with people is in the picture: their lights show on the night side.</summary>
        public bool Cities { get; init; }
    }

    /// <summary>Aim: where the object is in the picture, from -1 to 1 each way.</summary>
    internal readonly record struct Choice(float Yaw, Style Style, Vector2 Aim, float Mark, string Seen);

    /// <summary>What the camera looks at, from the object, for the object to be at that point of the picture.</summary>
    public static Vector3 LooksAt(Vector3 toCamera, float distance, Vector2 aim, float aspect)
    {
        var right = Vector3.Normalize(Vector3.Cross(-toCamera, Vector3.UnitY));
        var up = Vector3.Cross(right, -toCamera);
        return -(right * (aim.X * aspect) + up * aim.Y) * (HalfHeight * distance);
    }

    public static Choice? Still(Around a, Func<Style> style)
    {
        var chance = Random.Shared;
        var light = LightFor(a);
        bool eclipse = light == Light.Behind && a is { IsGlobe: true, Star: not null } && chance.Next(2) == 0;
        var found = new List<Choice>();
        for (int i = 0; i < Tries; i++)
        {
            var st = style();
            float yaw = eclipse && i % 3 == 0 ? AtTheEdge(a, st) : chance.NextSingle() * MathUtil.TwoPi;
            // Low in the picture, for the sky above; the camera still looks down a little, as the game expects.
            float lowest = MathF.Tan(MathUtil.DegreesToRadians(Math.Max(0f, st.StillPitch - LeastDown))) / HalfHeight;
            var aim = new Vector2((chance.Next(2) == 0 ? 1f : -1f) * Third * (0.8f + 0.4f * chance.NextSingle()), -Math.Min(0.3f, lowest) * chance.NextSingle());
            var (toCamera, distance) = Shots.Still(0f, yaw, st);
            if (Mark(a, toCamera, distance, aim, light) is { } m)
            {
                found.Add(new Choice(yaw, st, aim, m.Mark - Again(a, toCamera), m.Seen));
            }
        }
        return OneOfTheBest(found);
    }

    /// <summary>A cut to nearly the same angle looks like a mistake.</summary>
    private static float Again(Around a, Vector3 toCamera) => a.Before is not { } before ? 0f
        : 4f * (1f - Rise(MathF.Acos(Math.Clamp(Vector3.Dot(before, toCamera), -1f, 1f)), 0.45f, 0.65f));

    /// <summary>From where the star peeks from the edge of the planet on camera; by chance it hardly ever does.</summary>
    private static float AtTheEdge(Around a, Style st)
    {
        var way = a.Star!.Value.Way;
        var (_, distance) = Shots.Still(0f, 0f, st);
        float size = MathF.Asin(Math.Min(1f, 1f / (distance * a.Closeness))), down = MathUtil.DegreesToRadians(st.StillPitch);
        float aside = MathF.Sqrt(Math.Max(0f, size * size - down * down));
        return MathF.Atan2(-way.X, -way.Z) + (Random.Shared.Next(2) == 0 ? aside : -aside);
    }

    /// <summary>Mostly from the side; from behind in 1 of 4, or in 2 of 5 where there are city lights to see.</summary>
    private static Light LightFor(Around a) => Random.Shared.NextSingle() < (a.Cities ? 0.4f : 0.25f) ? Light.Behind : Light.Side;

    /// <summary>An orbit whose first scene has the best pictures; better if they come later than if they go by at once.</summary>
    public static Choice? Orbit(Around a, Func<(float Yaw, Style Style)> start, Func<float, Style, bool> isClear, float sceneLength)
    {
        var light = LightFor(a);
        var found = new List<Choice>();
        for (int i = 0; i < TriesOrbit; i++)
        {
            var (yaw, st) = start();
            if (!isClear(yaw, st))
            {
                continue;
            }
            float mark = 0f, best = float.MinValue;
            string seen = "";
            const int looks = 5;
            for (int n = 0; n < looks; n++)
            {
                float at = (n + 0.5f) / looks;
                var (toCamera, distance) = Shots.Orbit(at * sceneLength, yaw, st);
                if (Mark(a, toCamera, distance, Vector2.Zero, light) is not { } m)
                {
                    mark -= 1f; // something in the way
                    continue;
                }
                mark += m.Mark * (0.8f + 0.4f * at) / looks;
                if (m.Mark > best)
                {
                    (best, seen) = (m.Mark, m.Seen);
                }
            }
            found.Add(new Choice(yaw, st, Vector2.Zero, mark - Again(a, Shots.Orbit(0f, yaw, st).ToCamera), seen));
        }
        return OneOfTheBest(found);
    }

    /// <summary>Not always the very best: the same object would always get the same picture.</summary>
    private static Choice? OneOfTheBest(List<Choice> found)
    {
        if (found.Count == 0)
        {
            return null;
        }
        float best = found.Max(c => c.Mark);
        var good = found.Where(c => c.Mark > best - 0.6f).OrderByDescending(c => c.Mark).Take(5).ToList();
        return good[Random.Shared.Next(good.Count)];
    }

    /// <summary>Null when the camera would be inside something, or something would hide the object.</summary>
    internal static (float Mark, string Seen)? Mark(Around a, Vector3 toCamera, float distance, Vector2 aim, Light light)
    {
        float away = distance * a.Radius * a.Closeness;
        var camera = toCamera * away;
        foreach (var (way, room) in a.Solids)
        {
            // The nearest the line from the object to the camera comes to it; around the object itself anything goes.
            float along = MathUtil.Clamp(Vector3.Dot(way, toCamera), 0f, away);
            if ((camera - way).Length() <= room || (along > a.Radius && (toCamera * along - way).Length() <= room))
            {
                return null;
            }
        }
        var forward = Vector3.Normalize(LooksAt(toCamera, away, aim, a.Aspect) - camera);
        var right = Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        var up = Vector3.Cross(right, forward);
        // In half heights of the picture, and how far.
        Vector3 See(Vector3 point)
        {
            var p = point - camera;
            float deep = Vector3.Dot(p, forward);
            float scale = 1f / (Math.Max(deep, 1f) * HalfHeight);
            return new Vector3(Vector3.Dot(p, right) * scale, Vector3.Dot(p, up) * scale, deep);
        }

        var self = See(Vector3.Zero);
        float mark = 0f;
        float globes = 0f;
        string seen = "";
        foreach (var (way, radius) in a.Globes)
        {
            var at = See(way);
            float d = (way - camera).Length();
            if (at.Z <= 0f || d <= radius)
            {
                continue;
            }
            float size = radius / MathF.Sqrt(d * d - radius * radius) / HalfHeight;
            if (size < 0.03f)
            {
                continue; // a dot
            }
            var (cover, inside) = Covers(new Vector2(at.X, at.Y), size, a.Aspect);
            float worth;
            if (size > 0.95f)
            {
                worth = cover < 0.02f ? 0f : 2.4f * Rise(cover, 0.05f, 0.18f) * (1f - 0.7f * Rise(cover, 0.6f, 0.9f)); // too big to fit: a backdrop
            }
            else if (inside <= 0f)
            {
                worth = 0f;
            }
            else
            {
                worth = 2.6f * Rise(size, 0.03f, 0.3f) * (inside > 0.97f ? 1f : -0.6f); // cut, though it would fit
                float apart = (new Vector2(at.X, at.Y) - new Vector2(self.X, self.Y)).Length() / (size + 1f / (distance * HalfHeight));
                worth *= worth > 0f ? MathUtil.Lerp(0.45f, 1f, Rise(apart, 0.4f, 1f)) : 1f; // behind the object it is half lost
            }
            globes += worth;
            if (worth > 0.5f)
            {
                seen += $"globe over {cover * 100f:0}% of the picture, ";
            }
        }
        mark += Math.Clamp(globes, -2f, 3.2f);

        if (a.ToSun is { } sun)
        {
            var flat = Vector3.Normalize(new Vector3(toCamera.X, 0f, toCamera.Z));
            float front = Vector3.Dot(flat, sun); // 1 with the star behind the camera, -1 with it behind the object
            mark += 1.5f * (1f - Math.Abs(front - (light == Light.Side ? 0.35f : -0.8f)));
            seen += $"star at {MathUtil.RadiansToDegrees(MathF.Acos(Math.Clamp(front, -1f, 1f))):0} degrees, ";
        }

        if (a.Star is { } star && StarIn(a, star, camera, See(star.Way), out bool eclipse))
        {
            float room = Math.Abs(See(star.Way).X - self.X); // off the object, for both to be seen
            mark += (light == Light.Behind ? 2f : 0.6f) * (eclipse ? 1.4f : MathUtil.Lerp(0.6f, 1f, Rise(room, 0.1f, 0.5f)));
            seen += eclipse ? "the star at the edge of a globe, " : "the star in the picture, ";
        }

        float all = 0f, there = 0f;
        int count = 0;
        foreach (var way in a.Ships)
        {
            float weight = 1f / (1f + way.Length() / a.Radius * 0.1f);
            var at = See(way);
            all += weight;
            if (at.Z > a.Radius && Math.Abs(at.X) < a.Aspect * 0.95f && Math.Abs(at.Y) < 0.95f)
            {
                there += weight;
                count++;
            }
        }
        mark += all > 0f ? 2.2f * there / all * Math.Min(1f, all) : 0f;
        seen += $"{count} of {a.Ships.Count} ships around";

        // Looking into the picture, not out of it.
        mark -= 0.5f * Vector3.Dot(a.Heading, right) * Math.Sign(aim.X);
        return (mark, seen);
    }

    /// <summary>Whether the star is in the picture and not hidden; eclipse, when the edge of a globe crosses it.</summary>
    internal static bool StarIn(Around a, (Vector3 Way, float Radius) star, Vector3 camera, Vector3 at, out bool eclipse)
    {
        eclipse = false;
        if (at.Z <= 0f || Math.Abs(at.X) > a.Aspect * 0.92f || Math.Abs(at.Y) > 0.9f)
        {
            return false;
        }
        var way = star.Way - camera;
        float far = way.Length();
        way /= far;
        float own = MathF.Asin(Math.Min(1f, star.Radius / far));
        foreach (var (where, radius) in a.IsGlobe ? a.Globes.Append((Vector3.Zero, a.Radius)) : a.Globes)
        {
            var toGlobe = where - camera;
            float d = toGlobe.Length();
            if (d >= far || d <= radius)
            {
                continue; // the star itself, or behind it
            }
            float apart = MathF.Acos(Math.Clamp(Vector3.Dot(toGlobe / d, way), -1f, 1f)) - MathF.Asin(radius / d);
            if (apart < -0.6f * own)
            {
                return false; // hidden, or as good as
            }
            eclipse |= apart < own;
        }
        return true;
    }

    /// <summary>How much of the picture a globe covers, and how much of the globe is in the picture.</summary>
    internal static (float Cover, float Inside) Covers(Vector2 at, float size, float aspect)
    {
        if (Math.Abs(at.X) + size <= aspect && Math.Abs(at.Y) + size <= 1f)
        {
            return (MathF.PI * size * size / (4f * aspect), 1f);
        }
        int hits = 0;
        for (int y = 0; y < Rows; y++)
        {
            for (int x = 0; x < Columns; x++)
            {
                var p = new Vector2(((x + 0.5f) / Columns * 2f - 1f) * aspect, (y + 0.5f) / Rows * 2f - 1f);
                hits += (p - at).LengthSquared() < size * size ? 1 : 0;
            }
        }
        float cover = hits / (float)(Rows * Columns);
        return (cover, Math.Min(0.95f, cover * 4f * aspect / (MathF.PI * size * size)));
    }

    private static float Rise(float value, float from, float to) => MathUtil.SmoothStep(MathUtil.Clamp((value - from) / (to - from), 0f, 1f));
}
