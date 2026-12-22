using DistantWorlds.Types;

namespace DW2CinematicCam;

/// <summary>
/// The places the arrows go through, most interesting first: battles of ours, our colonies being invaded, what the
/// latest messages are about, our fleets and our working ships, our main colonies and spaceports. Only what is ours or a
/// message already told, so the camera never shows what the player can't know. Read again at each press.
/// </summary>
internal static class Places
{
    private const int Messages = 6, Colonies = 6, Working = 6, Spaceports = 6, Busy = 4, Crowd = 5;
    internal const int Battle = 0, News = 1, Quiet = 2;

    internal readonly record struct Place(string Why, StellarObject Item, int Rank);

    public static List<Place> Of(Empire empire, Galaxy galaxy)
    {
        var places = new List<Place>();
        var seen = new HashSet<StellarObject>(ReferenceEqualityComparer.Instance);
        void Add(string why, StellarObject item, int rank = Quiet)
        {
            if (item is { IsDestroyed: false } && seen.Add(item))
            {
                places.Add(new Place(why, item, rank));
            }
        }

        places.AddRange(Battles(empire));
        seen.UnionWith(places.Select(p => p.Item));
        var colonies = Copy(empire.Colonies).Where(o => o?.Colony != null).ToList();
        foreach (var colony in colonies.Where(o => o.Colony.InvasionType != InvasionType.Undefined))
        {
            Add(colony.Colony.InvasionType.ToString(), colony, News);
        }
        foreach (var message in Copy(empire.Messages).Where(m => m?.RelatedObject != null)
            .OrderByDescending(m => m.StarDate).DistinctBy(m => m.RelatedObject).Take(Messages))
        {
            Add(string.IsNullOrWhiteSpace(message.Title) ? "Message" : message.Title, message.RelatedObject, News);
        }
        foreach (var (port, _) in Copy(empire.Spaceports).Where(b => b is { IsDestroyed: false })
            .Select(b => (Port: b, Moving: Around(b, galaxy).Count(s => s.Speed > Shots.PassSpeed)))
            .Where(b => b.Moving >= Crowd).OrderByDescending(b => b.Moving).Take(Busy))
        {
            Add("Busy port", port);
        }
        foreach (var fleet in Copy(empire.Fleets).Where(f => f?.LeadShip != null).OrderByDescending(f => f.LeadShip.Speed))
        {
            Add("Fleet: " + fleet.Name, fleet.LeadShip);
        }
        foreach (var ship in Copy(empire.ExplorationShips).Concat(Copy(empire.ConstructionShips))
            .Where(s => s?.Mission != null).OrderByDescending(s => s.Speed).Take(Working))
        {
            Add(ship.Role.ToString(), ship);
        }
        foreach (var capital in empire.Capitals == null ? [] : Copy(empire.Capitals))
        {
            Add("Capital", capital);
        }
        foreach (var colony in colonies.OrderByDescending(o => o.CollisionSphereRadius).Take(Colonies))
        {
            Add("Colony", colony);
        }
        foreach (var port in Copy(empire.Spaceports).Take(Spaceports))
        {
            Add("Spaceport", port);
        }
        return places;
    }

    /// <summary>One ship per battle, the largest: the others are in the picture.</summary>
    public static List<Place> Battles(Empire empire) => Copy(empire.Ships)
        .Where(s => s is { IsDestroyed: false, InBattle: true } && !s.IsFighter)
        .GroupBy(s => s.LocationId).OrderByDescending(g => g.Count())
        .Select(g => new Place("Battle", g.MaxBy(s => s.CollisionSphereRadius), Battle)).ToList();

    /// <summary>The other ships where an object is.</summary>
    public static List<Ship> Around(StellarObject item, Galaxy galaxy) =>
        Copy(item.GetLocation(galaxy)?.Ships).Where(s => s is { IsDestroyed: false, IsBase: false } && !ReferenceEquals(s, item)).ToList();

    public static List<Orb> OrbsAround(StellarObject item, Galaxy galaxy) =>
        Copy(item.GetLocation(galaxy)?.Orbs).Where(o => o != null && !ReferenceEquals(o, item)).ToList();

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
