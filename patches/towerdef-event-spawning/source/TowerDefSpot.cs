using System.Collections.Generic;

using AAEmu.Game.Models.Game.World.Transform;

namespace AAEmu.Game.Models.Game.TowerDefs;

/// <summary>
/// A single candidate spawn position for a TowerDef (Crimson Rift) event.
/// </summary>
public class TowerDefSpot
{
    public uint WorldId { get; set; }
    public uint ZoneId { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }

    public WorldSpawnPosition ToPosition() => new()
    {
        WorldId = WorldId,
        ZoneId = ZoneId,
        X = X,
        Y = Y,
        Z = Z,
        Yaw = Yaw
    };
}

/// <summary>
/// Per-event config: a list of candidate spots (one is chosen at random per occurrence, like retail Crimson Rift)
/// plus whether the scheduler auto-launches this event at its in-game time-of-day. Persisted in Data/TowerDefSpots.json.
/// </summary>
public class TowerDefEventConfig
{
    public uint TowerDefId { get; set; }
    public bool AutoStart { get; set; }
    public List<TowerDefSpot> Spots { get; set; } = new();
}
