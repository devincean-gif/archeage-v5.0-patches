using System.Linq;

using AAEmu.Game.Core.Managers;
using AAEmu.Game.Core.Packets.G2C;
using AAEmu.Game.Models.Game;
using AAEmu.Game.Models.Game.Char;
using AAEmu.Game.Models.Game.TowerDefs;
using AAEmu.Game.Models.Game.World.Transform;
using AAEmu.Game.Utils.Scripts;

namespace AAEmu.Game.Scripts.Commands;

public class TowerDef : ICommand
{
    public string[] CommandNames { get; set; } = new[] { "towerdef", "tower_def" };

    public void OnLoad()
    {
        CommandManager.Instance.Register(CommandNames, this);
    }

    public string GetCommandLineHelp()
    {
        return "<action> <params>";
    }

    public string GetCommandHelpText()
    {
        return "Actions: list | start <id> [here] | startall | end <id> | next <id> <step> | setspot <id> [auto] | clearspots <id> | spots";
    }

    public void Execute(Character character, string[] args, IMessageOutput messageOutput)
    {
        if (args.Length == 0)
        {
            CommandManager.SendDefaultHelpText(this, messageOutput);
            return;
        }

        switch (args[0].ToLower())
        {
            case "list":
            {
                var active = TowerDefManager.Instance.GetActiveEvents().ToList();
                if (active.Count == 0)
                {
                    CommandManager.SendNormalText(this, messageOutput, "No active TowerDef events.");
                    break;
                }
                foreach (var e in active)
                    CommandManager.SendNormalText(this, messageOutput,
                        $"TowerDef {e.TowerDefId}: step {e.CurrentStep}, {e.SpawnedEntities.Count} entities, zone {e.ZoneId}.");
                break;
            }
            case "spots":
            {
                var events = TowerDefManager.Instance.GetEvents().ToList();
                if (events.Count == 0)
                {
                    CommandManager.SendNormalText(this, messageOutput, "No spots configured. Use: /towerdef setspot <id> [auto]");
                    break;
                }
                foreach (var e in events)
                {
                    CommandManager.SendNormalText(this, messageOutput,
                        $"Event {e.TowerDefId}: {e.Spots.Count} spot(s), autoStart={e.AutoStart}");
                    var i = 0;
                    foreach (var s in e.Spots)
                        CommandManager.SendNormalText(this, messageOutput,
                            $"   #{i++}: zone {s.ZoneId} ({s.X:F0},{s.Y:F0},{s.Z:F0})");
                }
                break;
            }
            case "start":
            {
                if (args.Length < 2 || !uint.TryParse(args[1], out var startId))
                {
                    CommandManager.SendErrorText(this, messageOutput, "Usage: /towerdef start <id> [here]");
                    return;
                }

                var useHere = args.Length >= 3 && args[2].ToLower() == "here";
                WorldSpawnPosition overridePos = useHere ? PositionOf(character) : null;

                var evt = TowerDefManager.Instance.StartEvent(startId, overridePos, 5);
                if (evt == null)
                {
                    CommandManager.SendErrorText(this, messageOutput,
                        $"Could not start TowerDef {startId} (no spot configured? try '/towerdef setspot {startId}' or '/towerdef start {startId} here').");
                    return;
                }

                // show the client-side rift UI to the triggering GM
                character.SendPacket(new SCTowerDefStartPacket(
                    new TowerDefKey { TowerDefId = startId, ZoneGroupId = 5 }, character.Transform.ZoneId));
                CommandManager.SendNormalText(this, messageOutput, $"TowerDef {startId} started.");
                break;
            }
            case "startall":
            {
                var started = 0;
                foreach (var e in TowerDefManager.Instance.GetEvents().Where(e => e.Spots.Count > 0).ToList())
                    if (TowerDefManager.Instance.StartEvent(e.TowerDefId) != null) started++;
                CommandManager.SendNormalText(this, messageOutput, $"Started {started} TowerDef event(s).");
                break;
            }
            case "end":
            {
                if (args.Length < 2 || !uint.TryParse(args[1], out var endId))
                {
                    CommandManager.SendErrorText(this, messageOutput, "Usage: /towerdef end <id>");
                    return;
                }

                TowerDefManager.Instance.EndEventById(endId);
                character.SendPacket(new SCTowerDefEndPacket(
                    new TowerDefKey { TowerDefId = endId, ZoneGroupId = 5 }, character.Transform.ZoneId));
                CommandManager.SendNormalText(this, messageOutput, $"TowerDef {endId} ended.");
                break;
            }
            case "next":
            {
                if (args.Length < 3 || !uint.TryParse(args[1], out var nextId) || !int.TryParse(args[2], out var step))
                {
                    CommandManager.SendErrorText(this, messageOutput, "Usage: /towerdef next <id> <step>");
                    return;
                }

                TowerDefManager.Instance.AdvanceWave(nextId, step);
                character.SendPacket(new SCTowerDefWaveStartPacket(
                    new TowerDefKey { TowerDefId = nextId, ZoneGroupId = 5 }, character.Transform.ZoneId, (uint)step));
                CommandManager.SendNormalText(this, messageOutput, $"TowerDef {nextId} advanced to wave {step}.");
                break;
            }
            case "setspot":
            {
                if (args.Length < 2 || !uint.TryParse(args[1], out var spotId))
                {
                    CommandManager.SendErrorText(this, messageOutput, "Usage: /towerdef setspot <id> [auto]");
                    return;
                }

                var autoStart = args.Length >= 3 && args[2].ToLower() == "auto";
                var pos = PositionOf(character);
                var count = TowerDefManager.Instance.AddSpot(spotId, pos, autoStart);
                CommandManager.SendNormalText(this, messageOutput,
                    $"Added spot #{count} for TowerDef {spotId}: zone {pos.ZoneId} ({pos.X:F0},{pos.Y:F0},{pos.Z:F0}). autoStart={autoStart}. Now {count} candidate(s).");
                break;
            }
            case "clearspots":
            {
                if (args.Length < 2 || !uint.TryParse(args[1], out var clearId))
                {
                    CommandManager.SendErrorText(this, messageOutput, "Usage: /towerdef clearspots <id>");
                    return;
                }

                var ok = TowerDefManager.Instance.ClearSpots(clearId);
                CommandManager.SendNormalText(this, messageOutput,
                    ok ? $"Cleared all spots for TowerDef {clearId}." : $"No spots configured for TowerDef {clearId}.");
                break;
            }
            default:
                CommandManager.SendErrorText(this, messageOutput, $"Unknown tower defense action {args[0]}");
                break;
        }
    }

    private static WorldSpawnPosition PositionOf(Character character)
    {
        var t = character.Transform;
        return new WorldSpawnPosition
        {
            WorldId = t.WorldId,
            ZoneId = t.ZoneId,
            X = t.World.Position.X,
            Y = t.World.Position.Y,
            Z = t.World.Position.Z,
            Yaw = t.World.Rotation.Z
        };
    }
}
