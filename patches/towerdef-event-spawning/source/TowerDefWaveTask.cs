using AAEmu.Game.Core.Managers;

namespace AAEmu.Game.Models.Tasks.TowerDefs;

public class TowerDefWaveTask : Task
{
    private readonly uint _towerDefId;
    private readonly int _step;

    public TowerDefWaveTask(uint towerDefId, int step)
    {
        _towerDefId = towerDefId;
        _step = step;
    }

    public override void Execute() => TowerDefManager.Instance.AdvanceWave(_towerDefId, _step);
}
