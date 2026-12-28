using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 → 메시 데이터. 빈 칸과 맞닿은 면만 만든다. 메인 스레드 전용(static 버퍼 재사용).
/// </summary>
/// <remarks>
/// 청크를 32×32칸 조각(patch) 4개로 나눠 만든다. 블록 하나를 고칠 때 청크 전체를 다시 굽지 않으면서,
/// 저장 단위(16³)마다 오브젝트를 두는 것보다 렌더러 수가 훨씬 적다(시야 49청크 기준 196개).
/// 세로 96칸을 모두 훑지 않는다. 표면 근처와 고친 구역의 y 범위만 본다.
/// </remarks>
public static class ChunkMesher
{
    public const int PATCH_SIZE     = 32;
    public const int PATCH_PER_SIDE = ChunkUtils.CHUNK_SIZE / PATCH_SIZE;
    public const int PATCH_COUNT    = PATCH_PER_SIDE * PATCH_PER_SIDE;

    public static readonly List<Vector3> Vertices  = new();
    public static readonly List<Vector3> Normals   = new();
    public static readonly List<Vector2> Uvs       = new();
    public static readonly List<int>     Triangles = new();

    private const int S = ChunkUtils.CHUNK_SIZE;

    public static int PatchIndex(int x, int z) => z / PATCH_SIZE * PATCH_PER_SIDE + x / PATCH_SIZE;

    /// <summary>조각 하나를 static 버퍼에 만든다. painter가 null이면 UV는 (0,0)이다.</summary>
    public static void Build(ChunkData data, in ChunkNeighbors n, int patch, ChunkPainter painter)
    {
        Vertices.Clear(); Normals.Clear(); Uvs.Clear(); Triangles.Clear();
        bool paint = painter != null;

        int x0 = patch % PATCH_PER_SIDE * PATCH_SIZE;
        int z0 = patch / PATCH_PER_SIDE * PATCH_SIZE;

        for (int z = z0; z < z0 + PATCH_SIZE; z++)
        for (int x = x0; x < x0 + PATCH_SIZE; x++)
        {
            GetScanRange(data, n, x, z, out int lo, out int hi);
            for (int y = lo; y < hi; y++)
            {
                if (!data.IsSolid(x, y, z)) continue;

                bool up = !data.IsSolid(x, y + 1, z);
                bool dn = !data.IsSolid(x, y - 1, z);
                bool e  = !Solid(data, n, x + 1, y, z);
                bool w  = !Solid(data, n, x - 1, y, z);
                bool nn = !Solid(data, n, x, y, z + 1);
                bool s  = !Solid(data, n, x, y, z - 1);
                if (!(up || dn || e || w || nn || s)) continue;

                Vector2 side = paint ? painter.GetUv(x, y, z, false) : default;
                if (up) AddFace(new(x, y + 1, z), new(0, 0, 1), new(1, 0, 0), Vector3.up, paint ? painter.GetUv(x, y, z, true) : default);
                if (dn) AddFace(new(x, y, z),     new(1, 0, 0), new(0, 0, 1), Vector3.down,    side);
                if (e)  AddFace(new(x + 1, y, z), new(0, 1, 0), new(0, 0, 1), Vector3.right,   side);
                if (w)  AddFace(new(x, y, z),     new(0, 0, 1), new(0, 1, 0), Vector3.left,    side);
                if (nn) AddFace(new(x, y, z + 1), new(1, 0, 0), new(0, 1, 0), Vector3.forward, side);
                if (s)  AddFace(new(x, y, z),     new(0, 1, 0), new(1, 0, 0), Vector3.back,    side);
            }
        }
    }

    /// <summary>면이 생길 수 있는 y 범위 [lo, hi). 표면과 옆 기둥 표면 사이, 그리고 고친 구역 주변이다.</summary>
    private static void GetScanRange(ChunkData data, in ChunkNeighbors n, int x, int z, out int lo, out int hi)
    {
        lo = hi = data.GetSurfaceTop(x, z);
        data.Edits?.ExpandRange(x, z, ref lo, ref hi);
        Include(data, n, x + 1, z, ref lo, ref hi);
        Include(data, n, x - 1, z, ref lo, ref hi);
        Include(data, n, x, z + 1, ref lo, ref hi);
        Include(data, n, x, z - 1, ref lo, ref hi);
        // 범위 바로 아래 칸도 윗면이 드러날 수 있다
        lo = Mathf.Max(lo - 1, ChunkUtils.MIN_Y);
        hi = Mathf.Min(hi, ChunkUtils.MAX_Y);
    }

    private static void Include(ChunkData data, in ChunkNeighbors n, int x, int z, ref int lo, ref int hi)
    {
        var d = Resolve(data, n, ref x, ref z);
        if (d == null) return;
        lo = Mathf.Min(lo, d.GetSurfaceTop(x, z));
        d.Edits?.ExpandRange(x, z, ref lo, ref hi);
    }

    // 맵 밖(null)은 막힌 것으로 본다 — 맵 테두리에 바닥까지 내려가는 벽을 만들지 않는다
    private static bool Solid(ChunkData data, in ChunkNeighbors n, int x, int y, int z)
    {
        var d = Resolve(data, n, ref x, ref z);
        return d == null || d.IsSolid(x, y, z);
    }

    // 청크 밖 좌표면 이웃 청크와 그 안의 좌표로 바꾼다
    private static ChunkData Resolve(ChunkData data, in ChunkNeighbors n, ref int x, ref int z)
    {
        if (x < 0)  { x += S; return n.west;  }
        if (x >= S) { x -= S; return n.east;  }
        if (z < 0)  { z += S; return n.south; }
        if (z >= S) { z -= S; return n.north; }
        return data;
    }

    // a × b = normal이 되도록 부른다 — Unity는 그 방향이 앞면이다
    private static void AddFace(Vector3 o, Vector3 a, Vector3 b, Vector3 normal, Vector2 uv)
    {
        int i = Vertices.Count;
        Vertices.Add(o); Vertices.Add(o + a); Vertices.Add(o + a + b); Vertices.Add(o + b);
        for (int k = 0; k < 4; k++) { Normals.Add(normal); Uvs.Add(uv); }
        Triangles.Add(i); Triangles.Add(i + 1); Triangles.Add(i + 2);
        Triangles.Add(i); Triangles.Add(i + 2); Triangles.Add(i + 3);
    }
}
