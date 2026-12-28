using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>마우스 기반 건물 배치. 블록 칸에 맞춰 놓고, 놓을 수 있는지는 BuildingGrid에 묻는다. R로 90° 회전.</summary>
public class BuildingPlacer : MonoBehaviour
{
    [Header("레이어")]
    public LayerMask groundLayer;

    [Header("프리뷰 머티리얼")]
    public Material previewValidMat;
    public Material previewInvalidMat;

    private BuildingBase _currentPrefab;
    private GameObject   _previewGO;
    private bool         _isPlacing;
    private Quaternion   _rotation = Quaternion.identity;

    private readonly List<(string oreId, float probability)> _oreBuffer = new();

    public bool         IsPlacing     => _isPlacing;
    public BuildingBase CurrentPrefab => _currentPrefab;

    // 컴포넌트를 처음 붙일 때 레이어 마스크를 이름으로 채운다
    private void Reset() => groundLayer = LayerMask.GetMask(ChunkInstance.GROUND_LAYER);

    private void Awake()
    {
        // 마스크가 비어 있으면 레이캐스트가 아무것도 맞히지 못해 배치가 조용히 안 된다
        if (groundLayer.value == 0)
            Debug.LogWarning("[BuildingPlacer] groundLayer가 비어 있습니다 — Ground 레이어를 지정하세요.", this);
    }

    public void BeginPlace(BuildingBase prefab)
    {
        if (prefab == null) { Debug.LogWarning("[BuildingPlacer] 프리팹이 비어 있습니다.", this); return; }
        CancelPlace();
        _currentPrefab = prefab;
        _isPlacing     = true;
        _previewGO     = Instantiate(prefab.gameObject);
        foreach (var col in _previewGO.GetComponentsInChildren<Collider>())
            col.enabled = false;
        // 프리뷰는 보이기만 해야 한다. 건물 스크립트를 꺼 두면 Start가 돌지 않아
        // TickManager·BuildingRegistry에 등록되지 않고 저장 대상에도 들어가지 않는다.
        foreach (var building in _previewGO.GetComponentsInChildren<BuildingBase>())
            building.enabled = false;
    }

    public void CancelPlace()
    {
        if (_previewGO != null) Destroy(_previewGO);
        _previewGO     = null;
        _currentPrefab = null;
        _isPlacing     = false;
    }

    private void Update()
    {
        if (!_isPlacing) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelPlace(); return; }
        if (Input.GetKeyDown(KeyCode.R)) _rotation *= Quaternion.Euler(0f, 90f, 0f);
        if (!TryGetTargetCell(out Vector3Int cell)) return;

        Vector3 pos = BuildingGrid.CellToPosition(cell);
        _previewGO.transform.SetPositionAndRotation(pos, _rotation);
        var world = VoxelWorld.Active;
        // 채굴기는 광맥이 있는 칸에만 — 광맥은 화면에 보이지 않으므로 프리뷰 색이 탐지기 역할을 한다
        bool canPlace = BuildingGrid.CanPlace(world, cell, _rotation, _currentPrefab.Footprint)
                     && (!(_currentPrefab is MinerBuilding) || HasOre(world, cell));
        SetPreviewMaterial(canPlace ? previewValidMat : previewInvalidMat);

        if (canPlace && Input.GetMouseButtonDown(0) && !IsPointerOverUI()) PlaceBuilding(pos);
    }

    // 커서가 잠겨 있으면 UI를 누를 수 없다 — 화면 가운데의 조준점 같은 UI가 배치를 막지 않게 한다
    private static bool IsPointerOverUI()
        => Cursor.lockState != CursorLockMode.Locked
        && EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

    private void PlaceBuilding(Vector3 pos)
    {
        var placed = Instantiate(_currentPrefab, pos, _rotation);
        // 레이어는 BuildingBase.Awake에서 자식까지 Building으로 정한다
        if (placed is MinerBuilding)
            Debug.Log("[BuildingPlacer] 채굴기 배치 — " +
                      string.Join(", ", _oreBuffer.Select(o => $"{o.oreId} {o.probability:P0}")));
        BuildingGrid.Add(placed);
        if (placed is ConveyorBelt belt) belt.ResolveConnections();
        BuildingGrid.ReconnectBeltsAround(placed);
        // TODO: 건설 비용 차감
        CancelPlace();
    }

    private bool HasOre(VoxelWorld world, Vector3Int cell)
    {
        world.GetOre(cell.x, cell.z, _oreBuffer);
        return _oreBuffer.Count > 0;
    }

    /// <summary>가리킨 블록 면에 맞닿은 빈 칸.</summary>
    private bool TryGetTargetCell(out Vector3Int cell)
    {
        cell = default;
        // MainCamera 태그가 없으면 Camera.main이 null — 매 프레임 NRE 대신 배치만 멈춘다
        var cam = Camera.main;
        if (cam == null) return false;
        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
        if (!Physics.Raycast(ray, out RaycastHit hit, 1000f, groundLayer)) return false;
        // 면 위의 점은 두 칸의 경계에 있으므로 법선 방향으로 조금 옮겨 칸을 정한다
        cell = ChunkUtils.WorldToCell(hit.point + hit.normal * 0.1f);
        return true;
    }

    private void SetPreviewMaterial(Material mat)
    {
        foreach (var rend in _previewGO.GetComponentsInChildren<Renderer>())
            rend.material = mat;
    }
}
