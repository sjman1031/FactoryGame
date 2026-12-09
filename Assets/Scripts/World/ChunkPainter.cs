using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 청크 지형에 칸 단위 색을 칠한다(64×64 텍스처, MaterialPropertyBlock — 머티리얼 복제 없음).
/// Chunk 프리팹에 ChunkInstance와 함께 붙이면 ChunkInstance.BuildMesh가 메시를 만든 직후 칠한다.
/// 게임과 지형 미리보기가 이 컴포넌트 하나로 칠하므로 두 화면의 색이 항상 같다.
/// </summary>
/// <remarks>
/// 텍스처 픽셀 (x, z) = 정점 (x, z)에서 시작하는 칸. BuildMesh의 UV가 (x/size, z/size)라서 그대로 맞는다.
/// 청크는 풀에서 재사용되므로 텍스처도 하나만 만들어 계속 다시 채운다.
/// </remarks>
[RequireComponent(typeof(MeshRenderer))]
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

    /// <summary>바꾼 뒤 <see cref="Repaint"/>를 불러야 화면에 반영된다.</summary>
    public Mode PaintMode { get => _mode; set => _mode = value; }

    private static readonly int MainTexId = Shader.PropertyToID("_MainTex"); // Built-in (Standard)
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap"); // URP로 바꿔도 동작하게

    // 메인 스레드에서만 칠하므로 모든 청크가 같은 버퍼를 쓴다
    private static Color32[] s_pixels;
    private static readonly List<(string oreId, float probability)> s_oreBuffer = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        s_pixels = null;
        s_oreBuffer.Clear();
    }

    private Texture2D             _texture;
    private MaterialPropertyBlock _mpb;
    private ChunkData             _data;

    private void OnDestroy()
    {
        if (_texture != null) Destroy(_texture);
    }

    /// <summary>이 청크의 데이터로 칠한다. 이후 <see cref="Repaint"/>는 같은 데이터를 다시 쓴다.</summary>
    public void Paint(ChunkData data)
    {
        _data = data;
        Repaint();
    }

    /// <summary>모드나 팔레트를 바꾼 뒤 다시 칠한다.</summary>
    public void Repaint()
    {
        if (_data == null) return;
        EnsureTexture();

        int size = ChunkUtils.CHUNK_SIZE;
        if (s_pixels == null || s_pixels.Length != size * size) s_pixels = new Color32[size * size];

        var palette = Palette;
        for (int z = 0; z < size; z++)
        for (int x = 0; x < size; x++)
        {
            float h = _data.GetHeight(x, z);
            s_pixels[z * size + x] = _mode switch
            {
                Mode.Height => palette.HeightColor(h),
                Mode.Ore    => OreCellColor(palette, _data.coord.x * size + x, _data.coord.y * size + z, h),
                _           => palette.PlainColor,
            };
        }
        _texture.SetPixels32(s_pixels);
        _texture.Apply(false);
    }

    private void EnsureTexture()
    {
        if (_texture != null) return;

        int size = ChunkUtils.CHUNK_SIZE;
        _texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name       = $"{name}_Paint",
            filterMode = FilterMode.Point,       // 칸 경계가 또렷하게 보이도록
            wrapMode   = TextureWrapMode.Clamp,
        };

        _mpb ??= new MaterialPropertyBlock();
        var renderer = GetComponent<MeshRenderer>();
        renderer.GetPropertyBlock(_mpb);
        _mpb.SetTexture(MainTexId, _texture);
        _mpb.SetTexture(BaseMapId, _texture);
        renderer.SetPropertyBlock(_mpb);
    }

    /// <summary>가장 확률이 높은 광물의 색. 진할수록 확률이 높다. 광물이 없으면 높이색을 어둡게.</summary>
    private static Color OreCellColor(TerrainPalette palette, int gx, int gz, float h)
    {
        var baseColor = Color.Lerp(palette.HeightColor(h), Color.gray, 0.6f) * 0.55f;
        ChunkGenerator.GetOreDistribution(gx, gz, h, s_oreBuffer);
        if (s_oreBuffer.Count == 0) return baseColor;

        var best = s_oreBuffer[0];
        for (int i = 1; i < s_oreBuffer.Count; i++)
            if (s_oreBuffer[i].probability > best.probability) best = s_oreBuffer[i];

        return Color.Lerp(baseColor, palette.GetOreColor(best.oreId), 0.35f + 0.65f * Mathf.Clamp01(best.probability));
    }
}
