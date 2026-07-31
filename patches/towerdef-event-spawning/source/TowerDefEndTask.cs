using AAEmu.Game.Core.Managers;

namespace AAEmu.Game.Models.Tasks.TowerDefs;

public class TowerDefEndTask : Task
{
    private readonly uint _towerDefId;

    public TowerDefEndTask(uint towerDefId)
    {
        _towerDefId = towerDefId;
    }

    public override void Execute() => TowerDefManager.Instance.EndEventById(_towerDefId);
}
