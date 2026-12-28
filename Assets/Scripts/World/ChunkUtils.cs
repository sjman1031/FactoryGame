using System.Collections.Generic;
using UnityEngine;

/// <summary>월드 좌표 ↔ 칸(블록) ↔ 청크 좌표 변환과 범위 계산.</summary>
/// <remarks>
/// 칸 (x, y, z)는 [x, x+1) × [y, y+1) × [z, z+1)을 차지한다. 칸의 가운데는 x+0.5, z+0.5다.
/// </remarks>
public static class ChunkUtils
{
    public const int CHUNK_SIZE   = 64;
    private const int CHUNK_SHIFT = 6;    // 64 = 1 << 6. 음수 좌표도 내림으로 나눠지도록 시프트를 쓴다

    /// <summary>파고 쌓을 수 있는 세로 범위 [MIN_Y, MAX_Y). 맨 아래 한 층은 팔 수 없는 기반암이다.</summary>
    public const int MIN_Y        = -32;
    public const int MAX_Y        = 64;
    public const int WORLD_HEIGHT = MAX_Y - MIN_Y;

    public static Vector2Int WorldToChunk(Vector3 worldPos) => new(
        Mathf.FloorToInt(worldPos.x / CHUNK_SIZE),
        Mathf.FloorToInt(worldPos.z / CHUNK_SIZE));

    public static Vector3 ChunkToWorld(Vector2Int coord)
        => new(coord.x * CHUNK_SIZE, 0f, coord.y * CHUNK_SIZE);

    /// <summary>그 점이 들어 있는 칸.</summary>
    public static Vector3Int WorldToCell(Vector3 p)
        => new(Mathf.FloorToInt(p.x), Mathf.FloorToInt(p.y), Mathf.FloorToInt(p.z));

    /// <summary>칸이 속한 청크.</summary>
    public static Vector2Int CellToChunk(int gx, int gz) => new(gx >> CHUNK_SHIFT, gz >> CHUNK_SHIFT);

    /// <summary>월드 칸 좌표(x 또는 z)를 청크 안 좌표(0~63)로.</summary>
    public static int ToLocal(int g) => g & (CHUNK_SIZE - 1);

    // result를 외부에서 전달받아 재사용 — 매 호출마다 new HashSet 생성 방지
    public static void GetCoordsInRange(Vector2Int center, int range, HashSet<Vector2Int> result)
    {
        result.Clear();
        for (int x = -range; x <= range; x++)
        for (int z = -range; z <= range; z++)
            result.Add(new Vector2Int(center.x + x, center.y + z));
    }
}
