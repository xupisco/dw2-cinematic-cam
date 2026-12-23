using DistantWorlds.Types;

namespace DW2CinematicCam;

/// <summary>
/// What changes from one shot to the next, drawn at its start: which way and how fast it turns, from where, how high,
/// going up or down, nearer or farther. Angles in degrees, distances in radii, seconds.
/// </summary>
internal readonly record struct Style(float Turn, float FromBow, float PitchFrom, float PitchTo, float DistanceFrom,
    float DistanceTo, float Half, float Approach, float StillDistance, float StillPitch, float StillPush, float PassSide, float PassUp)
{
    // The bigger the object, the calmer the turn: a planet fills the picture.
    private const float TurnShip = 4f, TurnBase = 3f, TurnOther = 2.5f;

    private static readonly (float From, float To)[] pitches = [(9, 15), (12, 30), (32, 14), (24, 24), (44, 30), (20, 40), (16, 10), (6, 11), (12, 7)];
    private static readonly (float From, float To)[] distances = [(3.6f, 3.0f), (3.0f, 4.2f), (4.5f, 3.1f), (3.5f, 3.5f), (3.2f, 3.7f)];

    public static Style Any(StellarObject item, float lastTurn)
    {
        var chance = Random.Shared;
        float Between(float a, float b) => a + (b - a) * chance.NextSingle();
        float speed = item is Ship ship ? (ship.IsBase ? TurnBase : TurnShip) : TurnOther;
        // Never the same way twice in a row.
        float side = lastTurn != 0f ? -MathF.Sign(lastTurn) : chance.Next(2) == 0 ? 1f : -1f;
        var pitch = pitches[chance.Next(pitches.Length)];
        var distance = distances[chance.Next(distances.Length)];
        return new Style(side * speed * Between(0.75f, 1.1f) * Options.Pace, Between(25f, 155f) * (chance.Next(2) == 0 ? 1f : -1f),
            pitch.From, pitch.To, distance.From, distance.To, Between(35f, 60f) / Options.Pace, chance.Next(3) == 0 ? 1.6f : 1f,
            Between(4.2f, 6.5f), Between(3f, 20f), chance.Next(3) == 0 ? -0.08f : 0.10f, Between(2.4f, 5f), Between(0.4f, 2.2f));
    }
}
