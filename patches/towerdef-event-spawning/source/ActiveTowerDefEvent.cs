using System;
using System.Collections.Generic;

using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Models.Tasks;

using NLog;

namespace AAEmu.Game.Models.Game.TowerDefs;

/// <summary>
/// Runtime state of a single in-progress TowerDef (Crimson Rift) event.
/// </summary>
public class ActiveTowerDefEvent
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    public uint TowerDefId { get; set; }
    public TowerDef Template { get; set; }
    public WorldSpawnPosition Spot { get; set; }
    public uint ZoneId { get; set; }
    public ushort ZoneGroupId { get; set; }
    public int CurrentStep { get; set; } = -1;
    public bool IsActive { get; set; } = true;

    // All NPCs we are responsible for: target NPC, flytraps, and combat mobs registered via SpawnEffect.
    public List<Npc> SpawnedEntities { get; } = new();
    // templateId -> kills accumulated for the current step.
    public Dictionary<uint, uint> KillCounters { get; } = new();

    // The currently pending timed-wave task (if the current prog auto-advances) and the force-end task.
    public AAEmu.Game.Models.Tasks.Task PendingWave { get; set; }
    public AAEmu.Game.Models.Tasks.Task EndTask { get; set; }

    public void TrackEntity(Npc npc)
    {
        if (npc == null) return;
        lock (SpawnedEntities)
        {
            if (!SpawnedEntities.Contains(npc))
                SpawnedEntities.Add(npc);
        }
    }

    public void CancelPendingWave()
    {
        try { PendingWave?.Cancel(); } catch (Exception ex) { Logger.Warn(ex, $"TowerDef {TowerDefId}: cancel wave failed"); }
        PendingWave = null;
    }

    public void CancelAllTasks()
    {
        CancelPendingWave();
        try { EndTask?.Cancel(); } catch (Exception ex) { Logger.Warn(ex, $"TowerDef {TowerDefId}: cancel end failed"); }
        EndTask = null;
    }

    public void DespawnAllEntities()
    {
        List<Npc> snapshot;
        lock (SpawnedEntities)
            snapshot = new List<Npc>(SpawnedEntities);

        foreach (var npc in snapshot)
        {
            try
            {
                if (npc == null) continue;
                if (npc.Spawner != null)
                    npc.Spawner.Despawn(npc);
                else
                    npc.Delete();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, $"TowerDef {TowerDefId}: failed despawning entity {npc?.ObjId}");
            }
        }
        lock (SpawnedEntities)
            SpawnedEntities.Clear();
        KillCounters.Clear();
    }
}
