using UnityEngine;

/// <summary>
/// 지형 파기·쌓기 도구. T로 켜고 끈다. 왼쪽 버튼 = 파기, 오른쪽 버튼 = 쌓기(누르고 있으면 반복).
/// 어디를 고칠지만 정한다. 고쳐도 되는지는 <see cref="TerrainEditRules"/>, 고치는 일은 <see cref="VoxelWorld"/>가 맡는다.
/// </summary>
public class TerrainEditTool : MonoBehaviour
{
    [SerializeField] private PlayerController _player;
    [Tooltip("연결하면 건물을 배치하는 동안 이 도구가 꺼진다.")]
    [SerializeField] private BuildingPlacer   _placer;

    [SerializeField, Min(1f)]    private float _reach          = 6f;
    [Tooltip("버튼을 누르고 있을 때 반복 간격(초)")]
    [SerializeField, Min(0.02f)] private float _repeatInterval = 0.2f;

    [SerializeField] private Color _allowedColor = Color.white;
    [SerializeField] private Color _blockedColor = Color.red;

    private const KeyCode TOGGLE_KEY = KeyCode.T;
    private const float   RAY_LENGTH = 100f;

    private bool  _active;
    private float _nextTime;
    private int   _mask, _groundLayer;

    private GameObject            _outline;
    private Mesh                  _outlineMesh;
    private Material              _outlineMaterial;
    private MeshRenderer          _outlineRenderer;
    private MaterialPropertyBlock _mpb;
    private static readonly int   ColorId = Shader.PropertyToID("_Color");

    private void Awake()
    {
        if (_player == null)
            Debug.LogError("[TerrainEditTool] PlayerController가 연결되지 않았습니다.", this);

        _groundLayer = LayerMask.NameToLayer(ChunkInstance.GROUND_LAYER);
        // Building도 함께 맞혀야 건물 너머의 땅을 고치지 않는다
        _mask = LayerMask.GetMask(ChunkInstance.GROUND_LAYER, "Building");
        CreateOutline();
    }

    private void OnDestroy()
    {
        // _outline은 자식이라 함께 파괴된다
        if (_outlineMesh != null)     Destroy(_outlineMesh);
        if (_outlineMaterial != null) Destroy(_outlineMaterial);
    }

    private void OnDisable() => SetActive(false);

    private void Update()
    {
        if (Input.GetKeyDown(TOGGLE_KEY)) SetActive(!_active);
        // 배치와 파기가 같은 클릭을 쓰므로 배치가 시작되면 물러난다
        if (_active && (Input.GetKeyDown(KeyCode.Escape) || (_placer != null && _placer.IsPlacing))) SetActive(false);
        if (!_active) return;

        var world = VoxelWorld.Active;
        if (world == null || _player == null || !TryGetTarget(out var block, out var empty))
        {
            _outline.SetActive(false);
            return;
        }

        ShowOutline(block, TerrainEditRules.CanDig(world, block, out _));

        if      (IsTriggered(0)) Dig(world, block);
        else if (IsTriggered(1)) Fill(world, empty);
    }

    // 처음 누른 프레임에는 바로, 그 뒤로는 간격마다
    private bool IsTriggered(int button)
    {
        if (!Input.GetMouseButtonDown(button) && !(Input.GetMouseButton(button) && Time.time >= _nextTime)) return false;
        _nextTime = Time.time + _repeatInterval;
        return true;
    }

    private void Dig(VoxelWorld world, Vector3Int cell)
    {
        if (TerrainEditRules.CanDig(world, cell, out string reason)) world.TrySetBlock(cell, BlockType.Air);
        else ReportBlocked(0, reason);
    }

    private void Fill(VoxelWorld world, Vector3Int cell)
    {
        // 자기 몸이 있는 칸에 쌓으면 블록 속에 갇힌다
        var bounds = new Bounds(cell + Vector3.one * 0.5f, Vector3.one * 0.95f);
        if (bounds.Intersects(_player.CC.bounds)) { ReportBlocked(1, "플레이어가 서 있는 칸입니다."); return; }

        if (TerrainEditRules.CanFill(world, cell, out string reason)) world.TrySetBlock(cell, BlockType.Ground);
        else ReportBlocked(1, reason);
    }

    // 누르고 있는 동안 같은 로그가 쌓이지 않게 누른 순간에만 알린다
    private static void ReportBlocked(int button, string reason)
    {
        if (Input.GetMouseButtonDown(button)) Debug.Log($"[TerrainEditTool] {reason}");
    }

    /// <summary>화면이 가리키는 블록과, 그 면에 맞닿은 빈 칸.</summary>
    private bool TryGetTarget(out Vector3Int block, out Vector3Int empty)
    {
        block = empty = default;
        var cam = Camera.main;
        if (cam == null) return false;

        if (!Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out var hit, RAY_LENGTH, _mask)) return false;
        if (hit.collider.gameObject.layer != _groundLayer) return false;

        // 면 위의 점은 두 칸의 경계에 있으므로 법선 방향으로 조금 옮겨 칸을 정한다
        block = ChunkUtils.WorldToCell(hit.point - hit.normal * 0.1f);
        empty = ChunkUtils.WorldToCell(hit.point + hit.normal * 0.1f);
        // 카메라가 아니라 플레이어 기준 거리 — 카메라를 멀리 둬도 손이 닿는 범위는 같다
        return (hit.point - _player.CC.bounds.center).sqrMagnitude <= _reach * _reach;
    }

    // ── 대상 표시 ────────────────────────────────────────────

    private void SetActive(bool active)
    {
        if (_active == active) return;
        _active = active;
        if (!active && _outline != null) _outline.SetActive(false);
    }

    private void ShowOutline(Vector3Int cell, bool allowed)
    {
        _outline.transform.position = cell + Vector3.one * 0.5f;
        _mpb.SetColor(ColorId, allowed ? _allowedColor : _blockedColor);
        _outlineRenderer.SetPropertyBlock(_mpb);
        _outline.SetActive(true);
    }

    private void CreateOutline()
    {
        const float h = 0.505f;   // 블록 면과 겹쳐 깜빡이지 않게 살짝 크게
        var vertices = new Vector3[8];
        var colors   = new Color[8];
        for (int i = 0; i < 8; i++)
        {
            vertices[i] = new Vector3((i & 1) == 0 ? -h : h, (i & 2) == 0 ? -h : h, (i & 4) == 0 ? -h : h);
            colors[i]   = Color.white;
        }
        _outlineMesh = new Mesh { name = "Block outline", vertices = vertices, colors = colors };
        _outlineMesh.SetIndices(new[] { 0,1, 2,3, 4,5, 6,7, 0,2, 1,3, 4,6, 5,7, 0,4, 1,5, 2,6, 3,7 }, MeshTopology.Lines, 0);

        _mpb     = new MaterialPropertyBlock();
        _outline = new GameObject("Block outline");
        _outline.transform.SetParent(transform, false);
        _outline.AddComponent<MeshFilter>().sharedMesh = _outlineMesh;
        _outlineRenderer = _outline.AddComponent<MeshRenderer>();

        var shader = Shader.Find("Sprites/Default");
        if (shader != null) _outlineRenderer.sharedMaterial = _outlineMaterial = new Material(shader);
        else Debug.LogWarning("[TerrainEditTool] Sprites/Default 셰이더가 없어 대상 표시가 제대로 보이지 않을 수 있습니다.", this);
        _outline.SetActive(false);
    }
}
