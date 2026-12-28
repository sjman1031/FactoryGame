using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

/// <summary>청크 하나에서 고친 구역(16×16×16)들. 고치지 않은 구역은 null이다.</summary>
public class ChunkEdits
{
    public const int SECTION_SIZE   = 16;
    public const int SECTION_BLOCKS = SECTION_SIZE * SECTION_SIZE * SECTION_SIZE;
    private const int PER_SIDE      = ChunkUtils.CHUNK_SIZE / SECTION_SIZE;
    public const int SECTION_COUNT  = PER_SIDE * PER_SIDE * (ChunkUtils.WORLD_HEIGHT / SECTION_SIZE);

    private readonly byte[][] _sections = new byte[SECTION_COUNT][];

    // 16×16 기둥마다 고친 구역이 있는 y 범위 [min, max). ChunkMesher가 살펴볼 범위를 정하는 데 쓴다.
    private readonly int[] _minY = new int[PER_SIDE * PER_SIDE];
    private readonly int[] _maxY = new int[PER_SIDE * PER_SIDE];

    public ChunkEdits()
    {
        for (int i = 0; i < _minY.Length; i++) { _minY[i] = int.MaxValue; _maxY[i] = int.MinValue; }
    }

    public static int SectionIndex(int x, int y, int z)
        => (y - ChunkUtils.MIN_Y) / SECTION_SIZE * (PER_SIDE * PER_SIDE) + z / SECTION_SIZE * PER_SIDE + x / SECTION_SIZE;

    // MIN_Y가 16의 배수라 음수 y도 & 15로 구역 안 좌표가 나온다
    public static int BlockIndex(int x, int y, int z) => (y & 15) << 8 | (z & 15) << 4 | (x & 15);

    public byte[] GetSection(int x, int y, int z) => _sections[SectionIndex(x, y, z)];
    public byte[] GetSection(int index)           => _sections[index];

    public void SetSection(int index, byte[] blocks)
    {
        _sections[index] = blocks;
        int column = index % (PER_SIDE * PER_SIDE);
        int y0     = ChunkUtils.MIN_Y + index / (PER_SIDE * PER_SIDE) * SECTION_SIZE;
        _minY[column] = Math.Min(_minY[column], y0);
        _maxY[column] = Math.Max(_maxY[column], y0 + SECTION_SIZE);
    }

    /// <summary>(x, z)가 속한 16×16 기둥의 고친 y 범위로 lo·hi를 넓힌다.</summary>
    public void ExpandRange(int x, int z, ref int lo, ref int hi)
    {
        int column = z / SECTION_SIZE * PER_SIDE + x / SECTION_SIZE;
        if (_minY[column] < lo) lo = _minY[column];
        if (_maxY[column] > hi) hi = _maxY[column];
    }
}

/// <summary>
/// 맵 전체에서 플레이어가 고친 블록. 청크가 내려가도 여기에는 남아 있다.
/// terrain.bin 읽기·쓰기 형식도 여기서 정한다(파일 경로·교체·백업은 SaveSystem).
/// </summary>
/// <remarks>
/// 형식: magic · version · 월드 시드 · GZip[ 구역 수 · (cx, cz, 구역 번호, 블록 4096바이트)×N · 체크섬 ].
/// GZipStream은 내용이 바뀐 파일을 걸러 주지 않는다(테스트로 확인). 그래서 체크섬을 직접 넣는다.
/// 시드는 world.bin과 짝이 맞는지 확인하는 데 쓴다 — 이전 월드의 수정 내용이 새 지형에 섞이지 않게.
/// </remarks>
public class TerrainEdits
{
    private const int MAGIC      = 0x31544746; // "FGT1"
    private const int VERSION    = 1;

    private readonly Dictionary<Vector2Int, ChunkEdits> _chunks = new();

    /// <summary>마지막 저장 뒤에 바뀐 것이 있는지. 없으면 terrain.bin을 다시 쓰지 않는다.</summary>
    public bool Dirty { get; private set; }

    public void MarkDirty() => Dirty = true;
    public void MarkSaved() => Dirty = false;

    /// <summary>고친 적이 없는 청크면 null.</summary>
    public ChunkEdits Get(Vector2Int coord) => _chunks.TryGetValue(coord, out var e) ? e : null;

    public ChunkEdits GetOrCreate(Vector2Int coord)
    {
        if (!_chunks.TryGetValue(coord, out var e)) _chunks[coord] = e = new ChunkEdits();
        return e;
    }

    public void Write(Stream stream, float worldSeed)
    {
        using (var header = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            header.Write(MAGIC);
            header.Write(VERSION);
            header.Write(worldSeed);
        }

        using var zip = new GZipStream(stream, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true);
        using var w   = new BinaryWriter(zip);

        int count = 0;
        foreach (var chunk in _chunks.Values)
            for (int i = 0; i < ChunkEdits.SECTION_COUNT; i++)
                if (chunk.GetSection(i) != null) count++;
        w.Write(count);
        uint hash = StartHash(worldSeed, count);

        foreach (var (coord, chunk) in _chunks)
            for (int i = 0; i < ChunkEdits.SECTION_COUNT; i++)
            {
                var blocks = chunk.GetSection(i);
                if (blocks == null) continue;
                w.Write(coord.x); w.Write(coord.y); w.Write(i);
                w.Write(blocks);
                hash = HashSection(hash, coord, i, blocks);
            }
        w.Write(hash);
    }

    // FNV-1a. 시드도 넣는다 — 시드가 손상된 파일을 "다른 월드의 파일"로 잘못 보고 조용히 넘기지 않게
    private static uint StartHash(float seed, int count)
        => HashInt(HashInt(2166136261, BitConverter.SingleToInt32Bits(seed)), count);

    private static uint HashInt(uint hash, int value) => unchecked((hash ^ (uint)value) * 16777619);

    private static uint HashSection(uint hash, Vector2Int coord, int index, byte[] blocks)
    {
        hash = HashInt(HashInt(HashInt(hash, coord.x), coord.y), index);
        foreach (byte b in blocks) hash = HashInt(hash, b);
        return hash;
    }

    /// <summary>형식이 다르거나 도중에 끊긴 파일이면 예외를 던진다. 모르는 블록 값은 그대로 보관한다.</summary>
    public static TerrainEdits Read(Stream stream, out float worldSeed)
    {
        using (var header = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            if (header.ReadInt32() != MAGIC || header.ReadInt32() != VERSION)
                throw new InvalidDataException("지원하지 않는 terrain.bin 형식입니다.");
            worldSeed = header.ReadSingle();
        }

        var       result = new TerrainEdits();
        using var zip    = new GZipStream(stream, CompressionMode.Decompress, leaveOpen: true);
        using var r      = new BinaryReader(zip);

        int count = r.ReadInt32();
        if (count < 0) throw new InvalidDataException("terrain.bin 구역 수가 잘못됐습니다.");
        uint hash = StartHash(worldSeed, count);
        for (int n = 0; n < count; n++)
        {
            var coord  = new Vector2Int(r.ReadInt32(), r.ReadInt32());
            int index  = r.ReadInt32();
            var blocks = r.ReadBytes(ChunkEdits.SECTION_BLOCKS);
            if (index < 0 || index >= ChunkEdits.SECTION_COUNT || blocks.Length != ChunkEdits.SECTION_BLOCKS)
                throw new InvalidDataException("terrain.bin 구역 데이터가 잘못됐습니다.");
            result.GetOrCreate(coord).SetSection(index, blocks);
            hash = HashSection(hash, coord, index, blocks);
        }
        if (r.ReadUInt32() != hash) throw new InvalidDataException("terrain.bin 내용이 손상됐습니다(체크섬 불일치).");
        return result;
    }
}
