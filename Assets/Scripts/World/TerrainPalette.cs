using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 지형 색 규칙(높이 그라디언트 · 광물 색). 게임 청크(ChunkPainter)와 지형 미리보기(TerrainPreview)가 같은 에셋을 쓴다.
/// 기본값은 TerrainPreview에서 정해 쓰던 값 그대로다 — 미리보기에서 보던 색이 게임에도 나온다.
/// </summary>
[CreateAssetMenu(menuName = "FactoryGame/Terrain Palette", fileName = "TerrainPalette")]
public class TerrainPalette : ScriptableObject
{
    [Serializable]
    public class OreColor
    {
        public string oreId;
        public Color  color = Color.white;
    }

    [SerializeField] private Gradient _heightGradient = DefaultGradient();
    [Tooltip("그라디언트 끝(1)에 해당하는 높이. SampleTerrain의 최대치는 약 26.")]
    [SerializeField, Min(0.01f)] private float _maxHeight = 26f;
    [Tooltip("단색 표시(미리보기 Plain 모드)에 쓰는 색")]
    [SerializeField] private Color _plainColor = new(0.75f, 0.75f, 0.75f);
    [Tooltip("HardcodedOreTable의 id와 맞춘다. 목록에 없는 id는 id에서 색을 정한다.")]
    [SerializeField] private List<OreColor> _oreColors = DefaultOreColors();

    [Header("땅속 — 표면 아래 블록과 쌓은 블록")]
    [SerializeField] private Color _dirtColor    = new(0.45f, 0.33f, 0.22f);
    [SerializeField] private Color _rockColor    = new(0.42f, 0.42f, 0.44f);
    [SerializeField] private Color _bedrockColor = new(0.15f, 0.15f, 0.17f);

    private Dictionary<string, Color> _oreColorMap;

    public IReadOnlyList<OreColor> OreColors => _oreColors;
    public Color PlainColor => _plainColor;

    public Color HeightColor(float height) => _heightGradient.Evaluate(Mathf.Clamp01(height / _maxHeight));

    public Color GetOreColor(string oreId)
    {
        if (_oreColorMap == null) RebuildOreColorMap();
        if (_oreColorMap.TryGetValue(oreId, out var c)) return c;

        // 목록에 없는 광물(테이블에 새로 추가됨)도 보이도록 id에서 색을 정한다 — 실행마다 같은 색
        uint hash = 2166136261;
        foreach (char ch in oreId) hash = (hash ^ ch) * 16777619;
        c = Color.HSVToRGB((hash % 360) / 360f, 0.8f, 1f);
        _oreColorMap[oreId] = c;
        return c;
    }

    // 인스펙터에서 광물 색을 바꾸면 다음 조회 때 다시 만든다
    private void OnValidate()
    {
        _oreColorMap = null;
        _atlasDirty  = true;
    }

    private void OnDisable() => ReleaseAtlas();

    private void RebuildOreColorMap()
    {
        _oreColorMap = new Dictionary<string, Color>();
        if (_oreColors == null) return;
        foreach (var o in _oreColors)
            if (o != null && !string.IsNullOrEmpty(o.oreId)) _oreColorMap[o.oreId] = o.color;
    }

    // ── 색상표 텍스처 ────────────────────────────────────────
    // 가로 = 블록의 y(세로 96칸), 세로 = 용도별 줄. 블록 면 하나가 픽셀 하나를 가리킨다.
    // 모든 청크가 이 텍스처 하나를 같이 쓴다. 색을 바꾸면 같은 텍스처를 다시 채운다.

    public  const int ROW_HEIGHT = 0;   // 높이색
    private const int ROW_MISC   = 1;   // 아래 MISC_* 색
    public  const int ROW_NO_ORE = 2;   // 광맥 모드에서 광물이 없는 칸
    private const int ROW_ORE    = 3;   // 광물마다 ORE_LEVELS줄(진하기)
    private const int ORE_LEVELS = 8;

    public const int MISC_DIRT = 0, MISC_ROCK = 1, MISC_BEDROCK = 2, MISC_PLAIN = 3;

    [NonSerialized] private Texture2D                    _atlas;
    [NonSerialized] private bool                         _atlasDirty;
    [NonSerialized] private IReadOnlyList<OreDefinition> _atlasOres;

    /// <summary>먼저 <see cref="EnsureAtlas"/>를 부른다.</summary>
    public Texture2D Atlas => _atlas;

    public void EnsureAtlas()
    {
        var ores = ChunkGenerator.Ores;
        if (_atlas != null && !_atlasDirty && _atlasOres == ores) return;

        int width = ChunkUtils.WORLD_HEIGHT, rows = ROW_ORE + ores.Count * ORE_LEVELS;
        if (_atlas != null && _atlas.height != rows) ReleaseAtlas();
        if (_atlas == null)
            _atlas = new Texture2D(width, rows, TextureFormat.RGBA32, false)
            {
                name       = $"{name}_Atlas",
                filterMode = FilterMode.Point,
                wrapMode   = TextureWrapMode.Clamp,
                hideFlags  = HideFlags.HideAndDontSave,
            };
        _atlasDirty = false;
        _atlasOres  = ores;

        var pixels = new Color32[width * rows];
        for (int i = 0; i < width; i++)
        {
            var height = HeightColor(ChunkUtils.MIN_Y + i + 1);   // 블록 윗면의 높이
            var noOre  = Color.Lerp(height, Color.gray, 0.6f) * 0.55f;
            noOre.a = 1f;
            pixels[ROW_HEIGHT * width + i] = height;
            pixels[ROW_NO_ORE * width + i] = noOre;
            for (int o = 0; o < ores.Count; o++)
            for (int l = 0; l < ORE_LEVELS; l++)
                pixels[(ROW_ORE + o * ORE_LEVELS + l) * width + i] =
                    Color.Lerp(noOre, GetOreColor(ores[o].id), 0.35f + 0.65f * l / (ORE_LEVELS - 1));
        }
        pixels[ROW_MISC * width + MISC_DIRT]    = _dirtColor;
        pixels[ROW_MISC * width + MISC_ROCK]    = _rockColor;
        pixels[ROW_MISC * width + MISC_BEDROCK] = _bedrockColor;
        pixels[ROW_MISC * width + MISC_PLAIN]   = _plainColor;
        _atlas.SetPixels32(pixels);
        _atlas.Apply(false);
    }

    /// <summary>높이 y인 블록의 row 줄 색 위치.</summary>
    public Vector2 CellUv(int y, int row) => Uv(y - ChunkUtils.MIN_Y, row);
    public Vector2 MiscUv(int misc)       => Uv(misc, ROW_MISC);

    private Vector2 Uv(int column, int row)
        => new((column + 0.5f) / ChunkUtils.WORLD_HEIGHT, (row + 0.5f) / (ROW_ORE + _atlasOres.Count * ORE_LEVELS));

    /// <summary>광물과 확률(0~1)에 맞는 줄. 테이블에 없는 광물이면 ROW_NO_ORE.</summary>
    public int OreRow(string oreId, float probability)
    {
        for (int i = 0; i < _atlasOres.Count; i++)
            if (_atlasOres[i].id == oreId)
                return ROW_ORE + i * ORE_LEVELS + Mathf.RoundToInt(Mathf.Clamp01(probability) * (ORE_LEVELS - 1));
        return ROW_NO_ORE;
    }

    private void ReleaseAtlas()
    {
        if (_atlas != null) DestroyImmediate(_atlas);   // 에디터에서 에셋이 내려갈 때도 불리므로 Immediate
        _atlas = null;
    }

    // ── 기본 팔레트 ──────────────────────────────────────────

    private static TerrainPalette s_default;

    /// <summary>
    /// 에셋을 지정하지 않았을 때 쓰는 기본 팔레트(코드 기본값).
    /// 바뀌지 않는 값이라 플레이 사이에 남아 있어도 안전하다 — 그래서 static 초기화를 하지 않는다.
    /// </summary>
    public static TerrainPalette Default
    {
        get
        {
            if (s_default == null)
            {
                s_default = CreateInstance<TerrainPalette>();
                s_default.name      = "TerrainPalette (default)";
                s_default.hideFlags = HideFlags.HideAndDontSave;
            }
            return s_default;
        }
    }

    private static Gradient DefaultGradient()
    {
        var g = new Gradient();
        g.SetKeys(
            new[]
            {
                new GradientColorKey(new Color(0.85f, 0.80f, 0.60f), 0.00f), // 평지(모래)
                new GradientColorKey(new Color(0.35f, 0.65f, 0.30f), 0.20f), // 풀
                new GradientColorKey(new Color(0.20f, 0.45f, 0.20f), 0.45f), // 숲
                new GradientColorKey(new Color(0.50f, 0.40f, 0.30f), 0.70f), // 흙
                new GradientColorKey(new Color(0.55f, 0.55f, 0.55f), 0.85f), // 바위
                new GradientColorKey(Color.white,                    1.00f), // 꼭대기
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        return g;
    }

    private static List<OreColor> DefaultOreColors() => new()
    {
        new OreColor { oreId = "iron_ore",   color = new Color(0.80f, 0.35f, 0.25f) },
        new OreColor { oreId = "copper_ore", color = new Color(1.00f, 0.60f, 0.15f) },
        new OreColor { oreId = "coal",       color = new Color(0.10f, 0.10f, 0.10f) },
        new OreColor { oreId = "quartz",     color = new Color(0.95f, 0.75f, 0.95f) },
        new OreColor { oreId = "uranium",    color = new Color(0.30f, 1.00f, 0.20f) },
    };
}
