using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using AAEmu.Commons.Utils;
using AAEmu.Game.Core.Managers.UnitManagers;
using AAEmu.Game.Core.Managers.World;
using AAEmu.Game.GameData;
using AAEmu.Game.Models.Game.NPChar;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.Units;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Models.Tasks.TowerDefs;

using NLog;

namespace AAEmu.Game.Core.Managers;

/// <summary>
/// Drives TowerDef (Crimson Rift) events: scheduling by in-game time-of-day, spawning the target NPC and
/// per-wave "flytrap" summoners (which spawn combat mobs via their OnSpawn skill -> Plot -> SpawnEffect),
/// tracking kill targets to advance waves, and cleaning up on end.
///
/// Like retail, each event id has multiple candidate spots and one is chosen at random per occurrence
/// (Cinderstone Moor=3 spots, Ynystere=2, Auroria=1). All auto events fire at their tod (one rift per zone).
/// Spots live in Data/TowerDefSpots.json (preserved across build-deploy); add one in-game with /towerdef setspot id.
/// </summary>
public class TowerDefManager : Singleton<TowerDefManager>
{
    private static readonly Logger Logger = LogManager.GetCurrentClassLogger();

    private readonly ConcurrentDictionary<uint, ActiveTowerDefEvent> _active = new();
    private readonly ConcurrentDictionary<uint, TowerDefEventConfig> _events = new();
    private readonly ConcurrentDictionary<uint, DateTime> _lastStart = new();
    private bool _loaded;

    private string SpotFilePath => Path.Combine(AppContext.BaseDirectory, "Data", "TowerDefSpots.json");

    public void Load()
    {
        if (_loaded) return;
        LoadConfig();
        // periodic schedule check (every 60 real seconds); first run after 60s so the world is fully up
        TaskManager.Instance.Schedule(new TowerDefScheduleTask(), TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(60));
        _loaded = true;
        var spotTotal = _events.Values.Sum(e => e.Spots.Count);
        Logger.Info($"TowerDefManager loaded. {_events.Count} event(s), {spotTotal} candidate spot(s).");
    }

    #region Spots / config

    /// <summary>Appends a candidate spot to the event. Returns the new candidate count for that event.</summary>
    public int AddSpot(uint towerDefId, WorldSpawnPosition pos, bool autoStart)
    {
        var cfg = _events.GetOrAdd(towerDefId, id => new TowerDefEventConfig { TowerDefId = id });
        cfg.Spots.Add(new TowerDefSpot
        {
            WorldId = pos.WorldId,
            ZoneId = pos.ZoneId,
            X = pos.X,
            Y = pos.Y,
            Z = pos.Z,
            Yaw = pos.Yaw
        });
        if (autoStart) cfg.AutoStart = true;
        SaveConfig();
        return cfg.Spots.Count;
    }

    public bool ClearSpots(uint towerDefId)
    {
        var removed = _events.TryRemove(towerDefId, out _);
        if (removed) SaveConfig();
        return removed;
    }

    public bool SetAutoStart(uint towerDefId, bool autoStart)
    {
        if (!_events.TryGetValue(towerDefId, out var cfg)) return false;
        cfg.AutoStart = autoStart;
        SaveConfig();
        return true;
    }

    public IEnumerable<TowerDefEventConfig> GetEvents() => _events.Values.OrderBy(e => e.TowerDefId);
    public IEnumerable<ActiveTowerDefEvent> GetActiveEvents() => _active.Values;

    private void LoadConfig()
    {
        try
        {
            var p = SpotFilePath;
            if (!File.Exists(p)) { Logger.Info("TowerDef: no spot file yet (GM-only until /towerdef setspot)."); return; }
            var opts = new JsonSerializerOptions
            {
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                PropertyNameCaseInsensitive = true
            };
            var file = JsonSerializer.Deserialize<ConfigFile>(File.ReadAllText(p), opts);
            if (file?.Events != null)
                foreach (var e in file.Events)
                    if (e != null) _events[e.TowerDefId] = e;
        }
        catch (Exception ex) { Logger.Error(ex, "TowerDef: failed loading spots."); }
    }

    private void SaveConfig()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SpotFilePath)!);
            var file = new ConfigFile { Events = _events.Values.OrderBy(e => e.TowerDefId).ToList() };
            File.WriteAllText(SpotFilePath, JsonSerializer.Serialize(file, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Logger.Error(ex, "TowerDef: failed saving spots."); }
    }

    private class ConfigFile { public List<TowerDefEventConfig> Events { get; set; } = new(); }

    #endregion

    #region Scheduling

    public void TryStartScheduledEvents()
    {
        if (_events.IsEmpty) return;
        var nowH = TimeManager.Instance.GetTime; // in-game hours 0..24
        foreach (var cfg in _events.Values)
        {
            if (!cfg.AutoStart || cfg.Spots.Count == 0) continue;
            if (_active.ContainsKey(cfg.TowerDefId)) continue;
            var td = TowerDefGameData.Instance.GetTowerDef(cfg.TowerDefId);
            if (td == null) continue;
            // dedupe: do not relaunch within 3 real hours
            if (_lastStart.TryGetValue(cfg.TowerDefId, out var last) && (DateTime.UtcNow - last).TotalHours < 3) continue;
            // crude tod window: start once we pass the configured in-game hour
            var tod = td.TimeOfDay;
            if (nowH >= tod && nowH < tod + 0.5f)
                StartEvent(cfg.TowerDefId);
        }
    }

    #endregion

    #region Lifecycle

    public ActiveTowerDefEvent StartEvent(uint towerDefId) => StartEvent(towerDefId, null, 5);

    public ActiveTowerDefEvent StartEvent(uint towerDefId, WorldSpawnPosition overridePos, ushort zoneGroupId)
    {
        var td = TowerDefGameData.Instance.GetTowerDef(towerDefId);
        if (td == null) { Logger.Warn($"TowerDef {towerDefId}: no such event."); return null; }
        if (_active.ContainsKey(towerDefId)) { Logger.Warn($"TowerDef {towerDefId}: already active."); return _active[towerDefId]; }

        var pos = overridePos ?? PickRandomSpot(towerDefId);
        if (pos == null)
        {
            Logger.Warn($"TowerDef {towerDefId}: no spot configured (use /towerdef setspot {towerDefId}).");
            return null;
        }
        // seeded spots store no zone; resolve it from the world position
        if (pos.ZoneId == 0)
            pos.ZoneId = WorldManager.Instance.GetZoneId(pos.WorldId, pos.X, pos.Y);

        var evt = new ActiveTowerDefEvent
        {
            TowerDefId = towerDefId,
            Template = td,
            Spot = pos,
            ZoneId = pos.ZoneId,
            ZoneGroupId = zoneGroupId
        };
        _active[towerDefId] = evt;
        _lastStart[towerDefId] = DateTime.UtcNow;

        if (td.TargetNpcSpawnId > 0)
            foreach (var n in SpawnAtSpot(td.TargetNpcSpawnId, pos))
                evt.TrackEntity(n);

        Logger.Info($"TowerDef {towerDefId} started at zone {pos.ZoneId} ({pos.X:F0},{pos.Y:F0},{pos.Z:F0}); {td.Progs?.Count ?? 0} progs.");

        ScheduleWave(evt, 0, td.FirstWaveAfter);
        ArmForceEnd(evt);
        return evt;
    }

    private WorldSpawnPosition PickRandomSpot(uint towerDefId)
    {
        if (!_events.TryGetValue(towerDefId, out var cfg) || cfg.Spots.Count == 0) return null;
        var idx = cfg.Spots.Count == 1 ? 0 : Rand.Next(0, cfg.Spots.Count);
        return cfg.Spots[idx].ToPosition();
    }

    public void AdvanceWave(uint towerDefId, int step)
    {
        if (!_active.TryGetValue(towerDefId, out var evt) || !evt.IsActive) return;
        var td = evt.Template;
        if (td.Progs == null || step < 0 || step >= td.Progs.Count) return;

        var prog = td.Progs[step];
        evt.CurrentStep = step;
        evt.PendingWave = null; // this wave task has now executed
        evt.KillCounters.Clear();

        var spawnedCount = 0;
        if (prog.SpawnTargets != null)
        {
            foreach (var st in prog.SpawnTargets)
            {
                if (st.SpawnTargetType == null || !st.SpawnTargetType.Contains("Spawner")) continue;
                foreach (var n in SpawnAtSpot(st.SpawnTargetId, evt.Spot))
                {
                    evt.TrackEntity(n);
                    // make the flytrap visible immediately (otherwise it hides under terrain in HoldPosition)
                    try { n.Ai?.GoToAlert(); } catch { /* non-flytrap AIs may not support it */ }
                    spawnedCount++;
                }
            }
        }

        var killCount = prog.KillTargets?.Count ?? 0;
        Logger.Info($"TowerDef {towerDefId}: wave {step} (prog {prog.Id}) spawned {spawnedCount} entit(ies), {killCount} kill target(s), condToNext={prog.CondToNextTime}.");

        // auto-advance only if this prog declares a timer; otherwise OnNpcKilled drives the advance
        var nextStep = step + 1;
        if (nextStep < td.Progs.Count && prog.CondToNextTime > 0)
            ScheduleWave(evt, nextStep, prog.CondToNextTime);
    }

    public void OnNpcKilled(Npc npc)
    {
        if (npc == null || _active.IsEmpty) return;
        foreach (var evt in _active.Values)
        {
            if (!evt.IsActive || evt.CurrentStep < 0) continue;
            var td = evt.Template;
            if (td.Progs == null || evt.CurrentStep >= td.Progs.Count) continue;
            var prog = td.Progs[evt.CurrentStep];
            if (prog.KillTargets == null || prog.KillTargets.Count == 0) continue;

            var isTarget = prog.KillTargets.Any(kt => kt.KillTargetType == "Npc" && kt.KillTargetId == npc.TemplateId);
            if (!isTarget) continue;

            evt.KillCounters.TryGetValue(npc.TemplateId, out var c);
            evt.KillCounters[npc.TemplateId] = c + 1;

            var allMet = prog.KillTargets
                .Where(kt => kt.KillTargetType == "Npc")
                .All(kt => evt.KillCounters.TryGetValue(kt.KillTargetId, out var cc) && cc >= kt.KillCount);

            if (allMet)
            {
                Logger.Info($"TowerDef {evt.TowerDefId}: wave {evt.CurrentStep} kill targets met.");
                evt.CancelPendingWave();
                var nextStep = evt.CurrentStep + 1;
                if (nextStep < td.Progs.Count)
                    ScheduleWave(evt, nextStep, prog.CondToNextTime); // usually 0 -> immediate
                else
                    EndEvent(evt);
            }
            return;
        }
    }

    public void EndEventById(uint towerDefId)
    {
        if (_active.TryGetValue(towerDefId, out var evt))
            EndEvent(evt);
    }

    public void EndEvent(ActiveTowerDefEvent evt)
    {
        if (evt == null) return;
        evt.IsActive = false;
        evt.CancelAllTasks();
        evt.DespawnAllEntities();
        _active.TryRemove(evt.TowerDefId, out _);
        Logger.Info($"TowerDef {evt.TowerDefId} ended.");
    }

    /// <summary>Called from NpcSpawner.DoSpawnEffect so Plot/SpawnEffect-spawned combat mobs are tracked for cleanup.</summary>
    public void RegisterSpawnedEntity(Npc npc, BaseUnit caster)
    {
        if (npc == null || caster is not Npc casterNpc || _active.IsEmpty) return;
        foreach (var evt in _active.Values)
        {
            bool hasCaster;
            lock (evt.SpawnedEntities) hasCaster = evt.SpawnedEntities.Contains(casterNpc);
            if (hasCaster) { evt.TrackEntity(npc); return; }
        }
    }

    #endregion

    #region Helpers

    private void ScheduleWave(ActiveTowerDefEvent evt, int step, float delaySeconds)
    {
        var task = new TowerDefWaveTask(evt.TowerDefId, step);
        evt.PendingWave = task;
        TaskManager.Instance.Schedule(task, TimeSpan.FromSeconds(Math.Max(0f, delaySeconds)));
    }

    private void ArmForceEnd(ActiveTowerDefEvent evt)
    {
        var endTask = new TowerDefEndTask(evt.TowerDefId);
        evt.EndTask = endTask;
        var secs = evt.Template.ForceEndTime <= 0 ? 3600f : evt.Template.ForceEndTime;
        TaskManager.Instance.Schedule(endTask, TimeSpan.FromSeconds(secs));
    }

    /// <summary>
    /// Builds a transient NpcSpawner for the given npc_spawners template id, positions it at the event spot,
    /// and spawns its member NPC(s). Returns the spawned NPCs so callers can track/alert them.
    /// </summary>
    private List<Npc> SpawnAtSpot(uint spawnerTemplateId, WorldSpawnPosition basePos)
    {
        var result = new List<Npc>();
        var template = NpcGameData.Instance.GetNpcSpawnerTemplate(spawnerTemplateId);
        if (template?.Npcs == null || template.Npcs.Count == 0)
        {
            Logger.Warn($"TowerDef: spawner template {spawnerTemplateId} missing or has no member NPCs.");
            return result;
        }

        var pos = basePos.Clone();
        var spawner = new NpcSpawner
        {
            Id = spawnerTemplateId,
            SpawnerId = spawnerTemplateId,
            UnitId = template.Npcs[0].MemberId,
            Template = template,
            Position = pos,
            NpcSpawnerIds = new List<uint> { spawnerTemplateId }
        };

        foreach (var nsn in template.Npcs)
        {
            try
            {
                nsn.NpcSpawnerTemplateId = spawnerTemplateId;
                if (string.IsNullOrEmpty(nsn.MemberType)) nsn.MemberType = "Npc";
                nsn.Position = pos;
                var spawned = nsn.Spawn(spawner);
                if (spawned != null) result.AddRange(spawned);
            }
            catch (Exception ex) { Logger.Warn(ex, $"TowerDef: spawn from template {spawnerTemplateId} failed."); }
        }
        return result;
    }

    #endregion
}
