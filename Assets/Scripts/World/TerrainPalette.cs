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
    private void OnValidate() => _oreColorMap = null;

    private void RebuildOreColorMap()
    {
        _oreColorMap = new Dictionary<string, Color>();
        if (_oreColors == null) return;
        foreach (var o in _oreColors)
            if (o != null && !string.IsNullOrEmpty(o.oreId)) _oreColorMap[o.oreId] = o.color;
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
