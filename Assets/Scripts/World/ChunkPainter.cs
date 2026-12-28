using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 블록 면마다 색을 정한다. 색은 <see cref="TerrainPalette"/>의 색상표 텍스처에 있고, 여기서는 그 위치(UV)를 고른다.
/// 게임과 지형 미리보기가 이 컴포넌트 하나로 칠하므로 두 화면의 색이 항상 같다.
/// </summary>
/// <remarks>
/// 모든 청크가 색상표 텍스처 하나를 같이 쓴다. 옆면과 동굴 벽도 칠할 수 있고 셰이더는 Standard 그대로다.
/// (이전에는 청크마다 위에서 내려다본 64×64 텍스처를 만들어서 옆면을 칠할 수 없었음)
/// </remarks>
public class ChunkPainter : MonoBehaviour
{
    public enum Mode { Height, Ore, Plain }

    [Tooltip("비워 두면 TerrainPalette.Default(코드 기본값)를 쓴다.")]
    [SerializeField] private TerrainPalette _palette;
    [SerializeField] private Mode           _mode = Mode.Height;

    public TerrainPalette Palette
    {
        get => _palette != null ? _palette : TerrainPalette.Default;
        set => _palette = value;
    }

    /// <summary>바꾼 뒤 <see cref="ChunkInstance.Rebuild"/>를 불러야 화면에 반영된다.</summary>
    public Mode PaintMode { get => _mode; set => _mode = value; }

    // 표면에서 이 깊이까지는 흙, 더 깊으면 바위
    private const int DIRT_DEPTH = 3;

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex"); // Built-in (Standard)
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap"); // URP로 바꿔도 동작하게

    private static readonly List<(string oreId, float probability)> s_oreBuffer = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => s_oreBuffer.Clear();

    private MaterialPropertyBlock _mpb;
    private ChunkData             _data;
    private TerrainPalette        _active;    // Prepare 때 고른 팔레트 — 면마다 null 검사를 하지 않게

    // 기둥마다 광맥 색의 줄 번호. 광맥은 지형을 고쳐도 변하지 않으므로 청크마다 한 번만 계산한다.
    private int[]     _oreRows;
    private ChunkData _oreRowsFor;

    /// <summary>메시를 만들기 직전에 ChunkInstance가 부른다.</summary>
    public void Prepare(ChunkData data)
    {
        _data   = data;
        _active = Palette;
        _active.EnsureAtlas();
        if (_mode == Mode.Ore && _oreRowsFor != data) BuildOreRows();
    }

    public void ApplyTo(Renderer renderer)
    {
        _mpb ??= new MaterialPropertyBlock();
        _mpb.SetTexture(MainTexId, _active.Atlas);
        _mpb.SetTexture(BaseMapId, _active.Atlas);
        renderer.SetPropertyBlock(_mpb);
    }

    /// <summary>블록 (x, y, z)의 윗면(top) 또는 나머지 면의 색 위치. x, z는 청크 안 좌표.</summary>
    public Vector2 GetUv(int x, int y, int z, bool top)
    {
        switch (_mode)
        {
            case Mode.Plain: return _active.MiscUv(TerrainPalette.MISC_PLAIN);
            // 광맥은 기둥 단위라서 땅을 파고 내려간 바닥에도 같은 광맥 색을 보여 준다
            case Mode.Ore:   return _active.CellUv(y, top ? _oreRows[z * ChunkUtils.CHUNK_SIZE + x] : TerrainPalette.ROW_NO_ORE);
        }

        if (y == ChunkUtils.MIN_Y) return _active.MiscUv(TerrainPalette.MISC_BEDROCK);
        int depth = _data.GetSurfaceTop(x, z) - 1 - y;   // 0 = 원본 표면, 음수 = 쌓은 블록
        if (depth == 0)            return _active.CellUv(y, TerrainPalette.ROW_HEIGHT);
        return _active.MiscUv(depth <= DIRT_DEPTH ? TerrainPalette.MISC_DIRT : TerrainPalette.MISC_ROCK);
    }

    // 가장 확률이 높은 광물의 색을 쓴다. 진할수록 확률이 높다.
    private void BuildOreRows()
    {
        int size = ChunkUtils.CHUNK_SIZE;
        _oreRows  ??= new int[size * size];
        _oreRowsFor = _data;

        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            ChunkGenerator.GetOreDistribution(_data.coord.x * size + x, _data.coord.y * size + z,
                                              _data.GetHeight(x, z), s_oreBuffer);
            int row = TerrainPalette.ROW_NO_ORE;
            if (s_oreBuffer.Count > 0)
            {
                var best = s_oreBuffer[0];
                for (int i = 1; i < s_oreBuffer.Count; i++)
                    if (s_oreBuffer[i].probability > best.probability) best = s_oreBuffer[i];
                row = _active.OreRow(best.oreId, best.probability);
            }
            _oreRows[z * size + x] = row;
        }
    }
}
