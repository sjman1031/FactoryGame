using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 칸 → 건물 점유표. 겹침 검사, 벨트 이웃 찾기, 지형 수정 규칙이 모두 이 표 하나를 본다.
/// 칸이 3차원이라 동굴 안 건물과 그 위 지상 건물을 구분한다.
/// </summary>
/// <remarks>
/// 물리 쿼리와 달리 콜라이더 크기나 동기화 시점에 결과가 좌우되지 않는다.
/// 건물 피벗은 바닥 가운데다. 여러 칸 건물은 피벗이 있는 칸에서 로컬 +x, +y, +z 쪽으로 뻗는다.
/// </remarks>
public static class BuildingGrid
{
    private static readonly Dictionary<Vector3Int, BuildingBase> _cells = new();

    private static readonly List<Vector3Int> s_cells = new();
    private static readonly Vector3Int[] SIDES =
        { new(1, 0, 0), new(-1, 0, 0), new(0, 0, 1), new(0, 0, -1) };

    // ── 좌표 ─────────────────────────────────────────────────

    /// <summary>건물 위치 → 바닥 칸. 바닥은 칸 경계(정수 y)에 있으므로 y는 반올림해 오차를 없앤다.</summary>
    public static Vector3Int PositionToCell(Vector3 p)
        => new(Mathf.FloorToInt(p.x), Mathf.RoundToInt(p.y), Mathf.FloorToInt(p.z));

    /// <summary>칸의 바닥 가운데. 건물을 놓는 위치다.</summary>
    public static Vector3 CellToPosition(Vector3Int c) => new(c.x + 0.5f, c.y, c.z + 0.5f);

    /// <summary>건물이 차지하는 칸을 전부 result에 채운다. 회전은 90° 단위로 본다.</summary>
    public static void GetCells(Vector3Int origin, Quaternion rotation, Vector3Int footprint, List<Vector3Int> result)
    {
        result.Clear();
        for (int y = 0; y < Mathf.Max(1, footprint.y); y++)
        for (int z = 0; z < Mathf.Max(1, footprint.z); z++)
        for (int x = 0; x < Mathf.Max(1, footprint.x); x++)
        {
            Vector3 r = rotation * new Vector3(x, 0f, z);
            result.Add(origin + new Vector3Int(Mathf.RoundToInt(r.x), y, Mathf.RoundToInt(r.z)));
        }
    }

    // ── 등록 ─────────────────────────────────────────────────

    public static BuildingBase Get(Vector3Int cell) => _cells.TryGetValue(cell, out var b) && b != null ? b : null;

    /// <summary>
    /// 건물이 차지하는 칸을 등록한다. 여러 번 불러도 된다.
    /// 이미 다른 건물이 있는 칸은 그대로 두고 경고한다.
    /// </summary>
    public static void Add(BuildingBase building)
    {
        CellsOf(building);
        foreach (var cell in s_cells)
        {
            var other = Get(cell);
            if (other != null && other != building)
                Debug.LogWarning($"[BuildingGrid] 칸 {cell}에 '{other.name}'이(가) 이미 있어 '{building.name}'을(를) 등록하지 못했습니다.", building);
            else
                _cells[cell] = building;
        }
    }

    /// <summary>본인이 등록한 칸만 지운다. 등록된 적이 없으면(배치 프리뷰) false.</summary>
    public static bool Remove(BuildingBase building)
    {
        bool removed = false;
        CellsOf(building);
        foreach (var cell in s_cells)
            if (_cells.TryGetValue(cell, out var b) && ReferenceEquals(b, building))
                removed |= _cells.Remove(cell);
        return removed;
    }

    private static void CellsOf(BuildingBase b)
        => GetCells(PositionToCell(b.transform.position), b.transform.rotation, b.Footprint, s_cells);

    // ── 조회 ─────────────────────────────────────────────────

    /// <summary>모든 칸이 비어 있고 바닥 칸마다 아래에 블록이 받쳐 주면 놓을 수 있다.</summary>
    public static bool CanPlace(VoxelWorld world, Vector3Int origin, Quaternion rotation, Vector3Int footprint)
    {
        if (world == null) return false;
        GetCells(origin, rotation, footprint, s_cells);
        foreach (var cell in s_cells)
        {
            if (cell.y >= ChunkUtils.MAX_Y || world.IsSolid(cell) || Get(cell) != null) return false;
            if (cell.y == origin.y && !world.IsSolid(cell + Vector3Int.down)) return false;
        }
        return true;
    }

    /// <summary>블록도 건물도 없는 칸인지. 열린 월드가 없으면 건물만 본다.</summary>
    public static bool IsOpen(Vector3Int cell)
        => Get(cell) == null && (VoxelWorld.Active == null || !VoxelWorld.Active.IsSolid(cell));

    /// <summary>건물 주변의 벨트가 앞뒤 건물을 다시 찾게 한다. 건물을 놓거나 없앤 뒤 부른다.</summary>
    public static void ReconnectBeltsAround(BuildingBase building)
    {
        CellsOf(building);
        foreach (var cell in s_cells) ReconnectBeltsNear(cell);
    }

    /// <summary>
    /// 이 칸이 막히거나 열릴 때 연결이 달라질 수 있는 벨트를 다시 잇는다. 블록을 고친 뒤에도 부른다.
    /// 벨트는 한 칸 높이 차이까지 이어지므로 옆 칸의 위아래도 보고,
    /// 이 칸을 지나 위로 올라가는 바로 아래 벨트도 본다.
    /// </summary>
    public static void ReconnectBeltsNear(Vector3Int cell)
    {
        Reconnect(cell + Vector3Int.down);
        foreach (var side in SIDES)
        for (int dy = -1; dy <= 1; dy++)
            Reconnect(cell + side + new Vector3Int(0, dy, 0));
    }

    private static void Reconnect(Vector3Int cell)
    {
        if (Get(cell) is ConveyorBelt belt) belt.ResolveConnections();
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => _cells.Clear();
}
