using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// 청크 하나의 지형 메시와 콜라이더. 풀에서 재사용된다.
/// 자식 오브젝트 4개(32×32칸 조각)로 나눠 그려서, 블록을 고치면 그 조각만 다시 만든다.
/// </summary>
/// <remarks>
/// 프리팹의 MeshRenderer는 그리지 않고 머티리얼을 정하는 데만 쓴다.
/// 조각 오브젝트는 코드로 만들어서 프리팹에 넣지 않아도 된다.
/// </remarks>
[RequireComponent(typeof(MeshRenderer))]
public class ChunkInstance : MonoBehaviour
{
    private class Patch
    {
        public Mesh         mesh;
        public MeshRenderer renderer;
        public MeshCollider collider;
    }

    public ChunkData Data { get; private set; }

    private readonly Patch[] _patches = new Patch[ChunkMesher.PATCH_COUNT];
    private ChunkNeighbors   _neighbors;
    private MeshRenderer     _template;
    private ChunkPainter     _painter;

    private void Awake()
    {
        // BuildingPlacer는 Ground 레이어로만 지면을 찾는다. 프리팹 설정을 빠뜨려도 배치가 되도록 여기서 정한다.
        // (BuildingBase가 Building 레이어를 정하는 것과 같은 방식)
        int layer = LayerMask.NameToLayer(GROUND_LAYER);
        if (layer >= 0) gameObject.layer = layer;
        else if (!s_warnedMissingLayer)
        {
            s_warnedMissingLayer = true;
            Debug.LogWarning($"[ChunkInstance] '{GROUND_LAYER}' 레이어가 없습니다 — Project Settings › Tags and Layers에 추가하세요. " +
                             "없으면 건물 배치가 지면을 찾지 못합니다.", this);
        }

        _template = GetComponent<MeshRenderer>();
        _template.enabled = false;
        for (int i = 0; i < _patches.Length; i++) _patches[i] = CreatePatch(i);
    }

    public const string GROUND_LAYER = "Ground";
    private static bool s_warnedMissingLayer;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => s_warnedMissingLayer = false;

    private Patch CreatePatch(int index)
    {
        var go = new GameObject($"Patch {index}") { layer = gameObject.layer };
        go.transform.SetParent(transform, false);

        // 메시는 조각마다 하나만 만들어 계속 다시 채운다 — 풀 재사용 때 메시가 쌓이지 않게
        var mesh = new Mesh();
        mesh.MarkDynamic();
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        return new Patch
        {
            mesh     = mesh,
            renderer = go.AddComponent<MeshRenderer>(),
            collider = go.AddComponent<MeshCollider>(),
        };
    }

    private void OnDestroy()
    {
        foreach (var p in _patches)
            if (p != null && p.mesh != null) Destroy(p.mesh);
    }

    // 풀에 들어갈 때 콜라이더를 비운다 — 다시 켤 때 이전 좌표의 메시를 쓸데없이 굽지 않게
    private void OnDisable()
    {
        foreach (var p in _patches)
            if (p != null && p.collider != null) p.collider.sharedMesh = null;
    }

    /// <summary>
    /// 청크 전체를 만든다. 이웃은 청크 경계의 면을 가리는 데 쓴다(맵 밖이면 null).
    /// 오브젝트를 켠 뒤에 불러야 한다 — 꺼진 MeshCollider는 비웠다가 같은 메시를 다시 넣으면 무시한다(2022.3에서 확인).
    /// </summary>
    public void BuildMesh(ChunkData data, ChunkNeighbors neighbors)
    {
        Data       = data;
        _neighbors = neighbors;
        Rebuild();
    }

    /// <summary>같은 데이터로 전부 다시 만든다. 색칠 모드나 팔레트를 바꿨을 때도 부른다.</summary>
    public void Rebuild()
    {
        for (int i = 0; i < _patches.Length; i++) RebuildPatch(i);
    }

    /// <summary>조각 하나만 다시 만든다. 블록을 고친 뒤 WorldStreamingManager가 부른다.</summary>
    public void RebuildPatch(int index)
    {
        if (Data == null) return;

        // 색칠은 선택 사항. 나중에 코드로 붙인 경우(TerrainPreview)도 잡도록 Awake가 아니라 여기서 찾는다
        if (_painter == null) _painter = GetComponent<ChunkPainter>();
        if (_painter != null) _painter.Prepare(Data);

        ChunkMesher.Build(Data, _neighbors, index, _painter);

        var p    = _patches[index];
        var mesh = p.mesh;
        mesh.Clear();
        mesh.name        = $"Chunk_{Data.coord}_{index}";
        mesh.indexFormat = ChunkMesher.Vertices.Count > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
        mesh.SetVertices(ChunkMesher.Vertices);
        mesh.SetNormals(ChunkMesher.Normals);
        mesh.SetUVs(0, ChunkMesher.Uvs);
        mesh.SetTriangles(ChunkMesher.Triangles, 0);

        p.renderer.sharedMaterial = _template.sharedMaterial;
        if (_painter != null) _painter.ApplyTo(p.renderer);

        // MeshCollider는 같은 메시를 다시 넣어야 바뀐 형태로 다시 굽는다
        p.collider.sharedMesh = null;
        if (ChunkMesher.Vertices.Count > 0) p.collider.sharedMesh = mesh;
    }
}
