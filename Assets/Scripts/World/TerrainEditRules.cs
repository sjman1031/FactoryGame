using UnityEngine;

/// <summary>
/// 지형을 고쳐도 되는지 정하는 규칙 한 곳. 도구가 늘어나도(평탄화 등) 모두 여기에 묻는다.
/// 안 되면 reason에 사용자에게 보여 줄 이유를 담는다.
/// </summary>
public static class TerrainEditRules
{
    public static bool CanDig(VoxelWorld world, Vector3Int cell, out string reason)
    {
        if (!world.IsEditable(cell)) { reason = "맵 가장자리와 기반암은 팔 수 없습니다."; return false; }
        if (!world.IsSolid(cell))    { reason = "이미 빈 칸입니다."; return false; }
        if (BuildingGrid.Get(cell + Vector3Int.up) != null)
        { reason = "건물을 받치고 있는 블록은 팔 수 없습니다."; return false; }
        reason = null;
        return true;
    }

    public static bool CanFill(VoxelWorld world, Vector3Int cell, out string reason)
    {
        if (!world.IsEditable(cell))         { reason = "여기에는 쌓을 수 없습니다."; return false; }
        if (world.IsSolid(cell))             { reason = "이미 블록이 있습니다."; return false; }
        if (BuildingGrid.Get(cell) != null)  { reason = "건물이 있는 칸입니다."; return false; }
        reason = null;
        return true;
    }
}
