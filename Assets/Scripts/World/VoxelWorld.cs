using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 월드 칸 좌표로 지형을 묻고 고치는 창구. 원본 높이(world.bin)와 고친 블록(TerrainEdits)을 합쳐서 답한다.
/// </summary>
/// <remarks>
/// 화면은 모른다 — 고치면 <see cref="BlockChanged"/>로 알리고, 메시는 WorldStreamingManager가 다시 만든다.
/// 건물도 모른다 — "건물 아래는 못 판다" 같은 규칙은 <see cref="TerrainEditRules"/>에 있다.
/// </remarks>
public class VoxelWorld
{
    /// <summary>지금 열려 있는 월드. SaveSystem이 정한다. 로딩 씬을 거치지 않으면 null.</summary>
    public static VoxelWorld Active { get; private set; }
    public static void SetActive(VoxelWorld world) => Active = world;

    private readonly Func<Vector2Int, bool>            _hasChunk;
    private readonly Func<Vector2Int, ChunkData>       _loadChunk;
    private readonly TerrainEdits                      _edits;
    private readonly Dictionary<Vector2Int, ChunkData> _cache = new();
    private readonly List<Vector2Int>                  _trimBuffer = new();

    /// <summary>블록이 바뀐 칸(월드 칸 좌표).</summary>
    public event Action<Vector3Int> BlockChanged;

    public VoxelWorld(Func<Vector2Int, bool> hasChunk, Func<Vector2Int, ChunkData> loadChunk, TerrainEdits edits)
    {
        _hasChunk  = hasChunk;
        _loadChunk = loadChunk;
        _edits     = edits;
    }

    // ── 청크 ─────────────────────────────────────────────────

    public bool HasChunk(Vector2Int coord) => _hasChunk(coord);

    /// <summary>맵 밖이거나 읽지 못하면 null.</summary>
    public ChunkData GetChunk(Vector2Int coord)
    {
        if (_cache.TryGetValue(coord, out var data)) return data;
        if (!_hasChunk(coord)) return null;

        data = _loadChunk(coord);
        if (data == null) return null;
        data.AttachEdits(_edits.Get(coord));
        return _cache[coord] = data;
    }

    public ChunkNeighbors GetNeighbors(Vector2Int c) => new(
        GetChunk(new Vector2Int(c.x - 1, c.y)), GetChunk(new Vector2Int(c.x + 1, c.y)),
        GetChunk(new Vector2Int(c.x, c.y - 1)), GetChunk(new Vector2Int(c.x, c.y + 1)));

    /// <summary>center에서 range보다 먼 청크의 높이 캐시를 버린다. 고친 블록은 TerrainEdits에 남는다.</summary>
    public void Trim(Vector2Int center, int range)
    {
        _trimBuffer.Clear();
        foreach (var c in _cache.Keys)
            if (Mathf.Abs(c.x - center.x) > range || Mathf.Abs(c.y - center.y) > range) _trimBuffer.Add(c);
        foreach (var c in _trimBuffer) _cache.Remove(c);
    }

    // ── 블록 ─────────────────────────────────────────────────

    /// <summary>막힌 칸인지. 맵 밖은 막힌 것으로 본다.</summary>
    public bool IsSolid(Vector3Int cell)
    {
        var data = GetChunk(ChunkUtils.CellToChunk(cell.x, cell.z));
        return data == null || data.IsSolid(ChunkUtils.ToLocal(cell.x), cell.y, ChunkUtils.ToLocal(cell.z));
    }

    /// <summary>
    /// 고칠 수 있는 자리인지. 맨 아래 기반암과 맵 가장자리 한 줄은 고칠 수 없다 —
    /// 뚫으면 맵 밖으로 떨어진다.
    /// </summary>
    public bool IsEditable(Vector3Int c)
        => c.y > ChunkUtils.MIN_Y && c.y < ChunkUtils.MAX_Y
        && _hasChunk(ChunkUtils.CellToChunk(c.x, c.z))
        && _hasChunk(ChunkUtils.CellToChunk(c.x - 1, c.z)) && _hasChunk(ChunkUtils.CellToChunk(c.x + 1, c.z))
        && _hasChunk(ChunkUtils.CellToChunk(c.x, c.z - 1)) && _hasChunk(ChunkUtils.CellToChunk(c.x, c.z + 1));

    /// <summary>블록을 바꾼다. 고칠 수 없는 자리거나 이미 같은 블록이면 false.</summary>
    public bool TrySetBlock(Vector3Int cell, byte block)
    {
        if (!IsEditable(cell)) return false;
        var coord = ChunkUtils.CellToChunk(cell.x, cell.z);
        var data  = GetChunk(coord);
        if (data == null) return false;

        int x = ChunkUtils.ToLocal(cell.x), z = ChunkUtils.ToLocal(cell.z);
        if (data.GetBlock(x, cell.y, z) == block) return false;

        if (data.Edits == null) data.AttachEdits(_edits.GetOrCreate(coord));
        data.SetBlock(x, cell.y, z, block);
        _edits.MarkDirty();
        BlockChanged?.Invoke(cell);
        return true;
    }

    /// <summary>그 기둥에서 가장 높은 블록의 윗면 y.</summary>
    public int GetTopY(int gx, int gz)
    {
        int y = ChunkUtils.MAX_Y;
        while (y > ChunkUtils.MIN_Y && !IsSolid(new Vector3Int(gx, y - 1, gz))) y--;
        return y;
    }

    // ── 광맥 ─────────────────────────────────────────────────

    /// <summary>
    /// 그 기둥의 광물별 확률. 항상 원본 높이로 계산하므로 땅을 파거나 쌓아도 변하지 않는다.
    /// 깊이와도 상관없다 — 동굴 안 채굴기는 바로 위 지표의 광맥을 캔다.
    /// </summary>
    public void GetOre(int gx, int gz, List<(string oreId, float probability)> result)
    {
        result.Clear();
        var data = GetChunk(ChunkUtils.CellToChunk(gx, gz));
        if (data == null) return;
        ChunkGenerator.GetOreDistribution(gx, gz, data.GetHeight(ChunkUtils.ToLocal(gx), ChunkUtils.ToLocal(gz)), result);
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => Active = null;
}
