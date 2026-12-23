using DistantWorlds.Types;

namespace DW2CinematicCam;

/// <summary>Changes the scene by itself: when to cut, and to which place.</summary>
internal sealed class Director
{
    internal enum Act { Stay, Angle, Cut }

    private const float Shortest = 8f, LongestBattle = 120f, BattleAgain = 180f;

    private readonly HashSet<StellarObject> shown = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, double> battles = new(); // location -> when it was last on camera

    private static float Length(ShotKind kind) => Options.SceneLength * (kind == ShotKind.Orbit ? 1f : 0.88f);

    /// <summary>How long a place is worth, in shots, from how much there is to see: less than one where there is hardly
    /// anything, up to four angles (a minute and a half) where there is a crowd.</summary>
    internal static float Worth(int things) => things switch { < 2 => 0.6f, < 7 => 1f, < 15 => 2f, < 30 => 3f, _ => 4f };

    /// <summary>What to do now, from how long the place and the angle have been on camera.</summary>
    internal static Act Decide(float onPlace, float onAngle, ShotKind kind, bool shotOver, bool battleHere, bool newBattle, bool others, float worth = 1f)
    {
        if (newBattle && !battleHere && onPlace >= Shortest)
        {
            return Act.Cut;
        }
        if (!shotOver && onAngle < Length(kind) * (battleHere ? 1f : Math.Min(1f, worth)))
        {
            return Act.Stay;
        }
        bool seen = battleHere ? onPlace >= LongestBattle : worth <= 1f || onPlace >= (worth - 0.5f) * Options.SceneLength;
        return others && seen ? Act.Cut : Act.Angle;
    }

    /// <summary>The place on camera, however it got there.</summary>
    public void Saw(StellarObject item, bool battle, double now)
    {
        shown.Add(item);
        if (battle)
        {
            battles[item.LocationId] = now;
        }
    }

    public bool IsNew(StellarObject battle, double now) =>
        !battles.TryGetValue(battle.LocationId, out double last) || now - last > BattleAgain;

    /// <summary>What is urgent goes first, in order; the rest by chance, all of it once before any comes again.</summary>
    public Places.Place? Next(List<Places.Place> places, StellarObject current, double now)
    {
        var others = places.Where(p => !ReferenceEquals(p.Item, current)).ToList();
        if (others.Count == 0)
        {
            return null;
        }
        var fresh = others.Where(p => p.Rank == Places.Battle ? IsNew(p.Item, now) : !shown.Contains(p.Item)).ToList();
        if (fresh.Count == 0)
        {
            shown.Clear();
            fresh = others;
        }
        int urgent = fresh.FindIndex(p => p.Rank < Places.Quiet);
        return fresh[urgent >= 0 ? urgent : Random.Shared.Next(fresh.Count)];
    }
}
