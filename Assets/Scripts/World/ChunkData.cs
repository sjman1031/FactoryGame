using UnityEngine;

/// <summary>블록 종류. terrain.bin에 바이트로 저장되므로 값을 바꾸지 말고 뒤에 추가한다. 0이 아니면 막힌 칸이다.</summary>
public static class BlockType
{
    public const byte Air    = 0;
    public const byte Ground = 1;
}

/// <summary>
/// 청크 하나의 지형 = 원본 높이(world.bin, 바뀌지 않음) + 플레이어가 고친 블록(terrain.bin).
/// </summary>
/// <remarks>
/// 블록을 전부 저장하지 않는다. 고치지 않은 칸은 "원본 표면보다 아래면 흙"으로 계산한다.
/// 원본 높이는 고친 뒤에도 그대로 남아 있어서 광맥 확률이 변하지 않는다.
/// </remarks>
public class ChunkData
{
    public readonly Vector2Int coord;
    public readonly float[]    heights;

    /// <summary>이 청크에서 고친 블록. 고친 적이 없으면 null.</summary>
    public ChunkEdits Edits { get; private set; }

    private int[] _tops;   // 원본 표면(정수). 높이를 채운 뒤 처음 물어볼 때 계산한다

    /// <summary>새로 생성할 때 — 빈 높이 배열을 만든다.</summary>
    public ChunkData(Vector2Int coord)
        : this(coord, new float[ChunkUtils.CHUNK_SIZE * ChunkUtils.CHUNK_SIZE]) { }

    /// <summary>파일에서 읽을 때 — 읽은 배열을 그대로 쓴다.</summary>
    public ChunkData(Vector2Int coord, float[] heights)
    {
        this.coord   = coord;
        this.heights = heights;
    }

    // ── 원본 높이 ─────────────────────────────────────────────

    public void SetHeight(int x, int z, float h)
    {
        heights[z * ChunkUtils.CHUNK_SIZE + x] = h;
        _tops = null;
    }

    /// <summary>생성 때의 높이. 지형을 고쳐도 변하지 않는다 — 광맥은 이 값으로 계산한다.</summary>
    public float GetHeight(int x, int z) => heights[z * ChunkUtils.CHUNK_SIZE + x];

    /// <summary>원본 지형의 윗면 y. 이 값보다 아래 칸이 흙이다.</summary>
    public int GetSurfaceTop(int x, int z)
    {
        if (_tops == null)
        {
            var tops = new int[heights.Length];
            for (int i = 0; i < tops.Length; i++)
                tops[i] = Mathf.Clamp(Mathf.RoundToInt(heights[i]), ChunkUtils.MIN_Y + 1, ChunkUtils.MAX_Y);
            _tops = tops;
        }
        return _tops[z * ChunkUtils.CHUNK_SIZE + x];
    }

    // ── 블록 ─────────────────────────────────────────────────

    /// <summary>x, z는 청크 안 좌표(0~63), y는 월드 y.</summary>
    public byte GetBlock(int x, int y, int z)
    {
        if (y < ChunkUtils.MIN_Y)  return BlockType.Ground;
        if (y >= ChunkUtils.MAX_Y) return BlockType.Air;

        var section = Edits?.GetSection(x, y, z);
        return section != null ? section[ChunkEdits.BlockIndex(x, y, z)] : NaturalBlock(x, y, z);
    }

    public bool IsSolid(int x, int y, int z) => GetBlock(x, y, z) != BlockType.Air;

    private byte NaturalBlock(int x, int y, int z)
        => y < GetSurfaceTop(x, z) ? BlockType.Ground : BlockType.Air;

    public void AttachEdits(ChunkEdits edits) => Edits = edits;

    /// <summary>블록을 바꾼다. 구역(16³)을 처음 고칠 때 원본 블록으로 채워 넣는다. Edits가 붙어 있어야 한다.</summary>
    public void SetBlock(int x, int y, int z, byte block)
    {
        var section = Edits.GetSection(x, y, z);
        if (section == null)
        {
            const int s = ChunkEdits.SECTION_SIZE;
            section = new byte[ChunkEdits.SECTION_BLOCKS];
            int x0 = x & ~(s - 1), y0 = y & ~(s - 1), z0 = z & ~(s - 1);
            for (int yy = y0; yy < y0 + s; yy++)
            for (int zz = z0; zz < z0 + s; zz++)
            for (int xx = x0; xx < x0 + s; xx++)
                section[ChunkEdits.BlockIndex(xx, yy, zz)] = NaturalBlock(xx, yy, zz);
            Edits.SetSection(ChunkEdits.SectionIndex(x, y, z), section);
        }
        section[ChunkEdits.BlockIndex(x, y, z)] = block;
    }
}

/// <summary>동서남북 이웃 청크. 맵 밖이면 null.</summary>
public readonly struct ChunkNeighbors
{
    public readonly ChunkData west, east, south, north;

    public ChunkNeighbors(ChunkData west, ChunkData east, ChunkData south, ChunkData north)
    {
        this.west = west; this.east = east; this.south = south; this.north = north;
    }
}
