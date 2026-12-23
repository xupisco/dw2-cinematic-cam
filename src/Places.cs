using DistantWorlds.Types;
using Stride.Core.Mathematics;

namespace DW2CinematicCam;

/// <summary>
/// The places the arrows go through, most interesting first: battles of ours, our colonies being invaded, what the
/// latest messages are about, our fleets and our working ships, our main colonies and spaceports. Only what is ours or a
/// message already told, so the camera never shows what the player can't know. Read again at each press.
/// </summary>
internal static class Places
{
    private const int Messages = 6, Colonies = 6, Working = 6, Spaceports = 6, Busy = 4, Crowd = 5, Lone = 2;
    internal const int Battle = 0, News = 1, Quiet = 2;

    internal readonly record struct Place(string Why, StellarObject Item, int Rank);

    public static List<Place> Of(Empire empire, Galaxy galaxy)
    {
        var places = new List<Place>();
        var seen = new HashSet<StellarObject>(ReferenceEqualityComparer.Instance);
        void Add(string why, StellarObject item, int rank = Quiet)
        {
            item = item is Ship ship ? BaseAround(ship, galaxy) ?? item : item; // just built, or docked: the port is what there is to see
            if (item is { IsDestroyed: false } && seen.Add(item))
            {
                places.Add(new Place(why, item, rank));
            }
        }

        places.AddRange(Battles(empire));
        seen.UnionWith(places.Select(p => p.Item));
        var colonies = Copy(empire.Colonies).Where(o => o?.Colony != null).ToList();
        foreach (var colony in colonies.Where(o => Options.Battles && o.Colony.InvasionType != InvasionType.Undefined))
        {
            Add(colony.Colony.InvasionType.ToString(), colony, News);
        }
        foreach (var message in Copy(empire.Messages).Where(m => Options.Messages && m?.RelatedObject != null)
            .OrderByDescending(m => m.StarDate).DistinctBy(m => m.RelatedObject).Take(Messages))
        {
            Add(string.IsNullOrWhiteSpace(message.Title) ? "Message" : message.Title, message.RelatedObject, News);
        }
        foreach (var (port, _) in Copy(empire.Spaceports).Where(b => Options.Spaceports && b is { IsDestroyed: false })
            .Select(b => (Port: b, Moving: Around(b, galaxy).Count(s => s.Speed > Shots.PassSpeed)))
            .Where(b => b.Moving >= Crowd).OrderByDescending(b => b.Moving).Take(Busy))
        {
            Add("Busy port", port);
        }
        foreach (var fleet in Copy(empire.Fleets).Where(f => Options.Fleets && f?.LeadShip != null).OrderByDescending(f => f.LeadShip.Speed))
        {
            Add("Fleet: " + fleet.Name, fleet.LeadShip);
        }
        foreach (var ship in Copy(empire.ExplorationShips).Concat(Copy(empire.ConstructionShips))
            .Where(s => Options.WorkingShips && s?.Mission != null).OrderByDescending(s => s.Speed).Take(Working))
        {
            Add(ship.Role.ToString(), ship);
        }
        foreach (var capital in empire.Capitals == null || !Options.Colonies ? [] : Copy(empire.Capitals))
        {
            Add("Capital", capital);
        }
        foreach (var colony in colonies.Where(_ => Options.Colonies).OrderByDescending(o => o.CollisionSphereRadius).Take(Colonies))
        {
            Add("Colony", colony);
        }
        foreach (var port in Copy(empire.Spaceports).Where(_ => Options.Spaceports).Take(Spaceports))
        {
            Add("Spaceport", port);
        }
        return LoneLast(places, item => IsAlone(item, galaxy));
    }

    /// <summary>Ships with nothing but space around make dull pictures: few of them, and after the rest.</summary>
    internal static List<Place> LoneLast(List<Place> places, Func<StellarObject, bool> isAlone)
    {
        var lone = places.Where(p => p.Rank != Battle && isAlone(p.Item)).ToList();
        return lone.Count == places.Count ? places
            : places.Except(lone).Concat(lone.Take(Lone).Select(p => p with { Rank = Quiet })).ToList();
    }

    private static bool IsAlone(StellarObject item, Galaxy galaxy)
    {
        var place = item is Ship ? item.GetLocation(galaxy) : null;
        return item is Ship && !Copy(place?.Orbs).Any(o => o != null)
            && !Copy(place?.Ships).Any(s => s is { IsDestroyed: false } && !ReferenceEquals(s, item));
    }

    /// <summary>One ship per battle, the largest: the others are in the picture.</summary>
    public static List<Place> Battles(Empire empire) => Copy(empire.Ships)
        .Where(s => Options.Battles && s is { IsDestroyed: false, InBattle: true } && !s.IsFighter)
        .GroupBy(s => s.LocationId).OrderByDescending(g => g.Count())
        .Select(g => new Place("Battle", g.MaxBy(s => s.CollisionSphereRadius), Battle)).ToList();

    /// <summary>The other ships where an object is.</summary>
    public static List<Ship> Around(StellarObject item, Galaxy galaxy) =>
        Copy(item.GetLocation(galaxy)?.Ships).Where(s => s is { IsDestroyed: false, IsBase: false } && !ReferenceEquals(s, item)).ToList();

    /// <summary>The base a ship is inside of, as when just built.</summary>
    public static Ship BaseAround(Ship ship, Galaxy galaxy) => ship.IsBase ? null
        : Copy(ship.GetLocation(galaxy)?.Ships).FirstOrDefault(b => b is { IsDestroyed: false, IsBase: true }
            && Way(ship, b).Length() < b.CollisionSphereRadius * 1.15f);

    /// <summary>The planets, moons and bases a camera should not be inside of: where each is from an object, and how much room it takes.</summary>
    public static List<(Vector3 Way, float Room)> SolidsAround(StellarObject item, Galaxy galaxy)
    {
        var place = item.GetLocation(galaxy);
        return Copy(place?.Orbs).Where(o => o != null && !ReferenceEquals(o, item)).Select(o => (Way(item, o), o.CollisionSphereRadius * 1.3f))
            .Concat(Copy(place?.Ships).Where(b => b is { IsDestroyed: false, IsBase: true } && !ReferenceEquals(b, item))
                .Select(b => (Way(item, b), b.CollisionSphereRadius * 1.15f))).ToList();
    }

    /// <summary>The planets, moons and stars there, as seen: with their real size.</summary>
    public static List<(Vector3 Way, float Radius)> GlobesAround(StellarObject item, Galaxy galaxy) =>
        Copy(item.GetLocation(galaxy)?.Orbs).Where(o => o != null && !ReferenceEquals(o, item)).Select(o => (Way(item, o), (float)o.CollisionSphereRadius)).ToList();

    /// <summary>A planet with people, there or the object itself.</summary>
    public static bool HasCities(StellarObject item, Galaxy galaxy) =>
        item is Orb { Colony: not null } || Copy(item.GetLocation(galaxy)?.Orbs).Any(o => o?.Colony != null);

    /// <summary>From one object to another, in the picture's axes, which point the other way from the map's.</summary>
    public static Vector3 Way(StellarObject from, StellarObject to) => new(from.GalaxyX - to.GalaxyX, 0f, from.GalaxyY - to.GalaxyY);

    /// <summary>The place after (or before) the one on camera; from the first when that one is not in the list.</summary>
    internal static int Next(int count, int current, int step) =>
        count == 0 ? -1 : current < 0 ? (step > 0 ? 0 : count - 1) : ((current + step) % count + count) % count;

    /// <summary>The game changes its lists on other threads.</summary>
    private static List<T> Copy<T>(IEnumerable<T> list)
    {
        for (int i = 0; list != null && i < 3; i++)
        {
            try
            {
                return new List<T>(list);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        }
        return new List<T>();
    }
}
