using AAEmu.Game.Core.Managers;

namespace AAEmu.Game.Models.Tasks.TowerDefs;

public class TowerDefScheduleTask : Task
{
    public override void Execute() => TowerDefManager.Instance.TryStartScheduledEvents();
}
