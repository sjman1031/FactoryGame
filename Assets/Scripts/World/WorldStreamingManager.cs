using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 플레이어 위치 기준 청크(지형) 로드/언로드.
/// 건물은 내리지 않는다 — 청크가 내려가면 그 위 건물의 렌더러만 끈다.
///
/// 로드는 프레임 예산 큐로 처리한다: 필요한 청크를 가까운 순서로 줄 세우고 프레임마다 몇 개씩만 만든다.
/// (이전에는 async + Task.Yield로 시야 안 청크 전부를 한 프레임에 메시까지 구워 스파이크가 났고,
///  예외는 버려진 Task 안에 묻혔고, 재사용 청크가 이전 메시로 한 프레임 보였음)
/// </summary>
public class WorldStreamingManager : SingletonManager<WorldStreamingManager>
{
    [SerializeField] private int              _viewDistance   = 3;
    [Tooltip("프레임마다 만들 최대 청크 수. 메시·콜라이더 굽기가 무거우므로 작게 둔다.")]
    [SerializeField] private int              _chunksPerFrame = 2;
    [SerializeField] private PlayerController _player;
    [SerializeField] private ChunkInstance    _chunkPrefab;

    private readonly Dictionary<Vector2Int, ChunkInstance> _loaded = new();
    private readonly Queue<ChunkInstance>                  _pool   = new();

    // 재사용 버퍼 — 청크 경계를 넘을 때마다 할당하지 않는다
    private readonly HashSet<Vector2Int> _neededCache = new();
    private readonly List<Vector2Int>    _toUnload    = new();
    // 아직 만들지 않은 청크. 가까운 것이 앞에 오도록 정렬해 둔다.
    private readonly List<Vector2Int>    _pending     = new();

    // 블록이 바뀌어 다시 만들어야 하는 조각. 한 프레임에 여러 번 바뀌어도 한 번만 만든다.
    private readonly HashSet<(Vector2Int coord, int patch)> _dirtyPatches = new();
    private VoxelWorld _world;

    // 높이 캐시를 남겨 두는 거리. 시야 밖 한 칸은 경계 면을 가리는 데 필요하고, 한 칸은 여유다.
    private const int CACHE_MARGIN = 2;

    private Vector2Int _lastChunk = new(int.MaxValue, int.MaxValue);

    public bool IsChunkLoaded(Vector2Int coord) => _loaded.ContainsKey(coord);

    private void Update()
    {
        // 로딩 씬을 거치지 않고 게임 씬을 바로 실행하면 열린 월드가 없다 — 매 청크마다 NRE 대신 대기
        if (_player == null || !BindWorld()) return;

        var current = ChunkUtils.WorldToChunk(_player.transform.position);
        if (current != _lastChunk)
        {
            _lastChunk = current;
            UpdateChunks(current);
        }
        ProcessPending();
    }

    // 블록을 고치는 쪽의 Update가 모두 끝난 뒤 같은 프레임에 반영한다
    private void LateUpdate()
    {
        if (_dirtyPatches.Count == 0) return;
        foreach (var (coord, patch) in _dirtyPatches)
            if (_loaded.TryGetValue(coord, out var chunk)) chunk.RebuildPatch(patch);
        _dirtyPatches.Clear();
    }

    /// <summary>열린 월드의 변경 알림을 받는다. 열린 월드가 없으면 false.</summary>
    private bool BindWorld()
    {
        if (_world == VoxelWorld.Active) return _world != null;
        if (_world != null) _world.BlockChanged -= OnBlockChanged;
        _world = VoxelWorld.Active;

        // 떠 있는 청크는 이전 월드의 데이터를 들고 있다 — 모두 내리고 새 월드에서 다시 만든다
        _toUnload.Clear();
        _toUnload.AddRange(_loaded.Keys);
        foreach (var coord in _toUnload) Unload(coord);
        _pending.Clear();
        _dirtyPatches.Clear();
        _lastChunk = new Vector2Int(int.MaxValue, int.MaxValue);

        if (_world == null) return false;
        _world.BlockChanged += OnBlockChanged;
        return true;
    }

    // 청크나 조각의 경계에 있는 블록은 옆 조각의 면도 바꾼다
    private void OnBlockChanged(Vector3Int cell)
    {
        MarkDirty(cell.x, cell.z);
        MarkDirty(cell.x - 1, cell.z);
        MarkDirty(cell.x + 1, cell.z);
        MarkDirty(cell.x, cell.z - 1);
        MarkDirty(cell.x, cell.z + 1);
        BuildingGrid.ReconnectBeltsNear(cell);   // 높이가 다른 벨트 사이가 막히거나 열렸을 수 있다
    }

    private void MarkDirty(int gx, int gz)
        => _dirtyPatches.Add((ChunkUtils.CellToChunk(gx, gz),
                              ChunkMesher.PatchIndex(ChunkUtils.ToLocal(gx), ChunkUtils.ToLocal(gz))));

    /// <summary>
    /// 그 위치의 청크를 바로 만든다. 불러온 플레이어를 놓기 전에 발밑 지형이 있어야
    /// 첫 물리 프레임에 떨어지지 않는다.
    /// </summary>
    public void EnsureLoaded(Vector3 position)
    {
        var coord = ChunkUtils.WorldToChunk(position);
        if (_chunkPrefab == null || !BindWorld() || _loaded.ContainsKey(coord) || !_world.HasChunk(coord)) return;
        Load(coord);
        Physics.SyncTransforms();
    }

    private void UpdateChunks(Vector2Int center)
    {
        ChunkUtils.GetCoordsInRange(center, _viewDistance, _neededCache);
        // 맵 밖 좌표는 처음부터 빼 둔다 — 경계를 넘을 때마다 없는 청크를 읽으려다 경고가 쌓이지 않게
        _neededCache.RemoveWhere(c => !_world.HasChunk(c));

        _pending.Clear();
        foreach (var coord in _neededCache)
            if (!_loaded.ContainsKey(coord)) _pending.Add(coord);
        _pending.Sort((a, b) => (a - center).sqrMagnitude.CompareTo((b - center).sqrMagnitude));

        // Unload 대상 수집 후 별도 순회 — 순회 중 _loaded 수정 방지
        _toUnload.Clear();
        foreach (var coord in _loaded.Keys)
            if (!_neededCache.Contains(coord)) _toUnload.Add(coord);
        foreach (var coord in _toUnload) Unload(coord);
        _world.Trim(center, _viewDistance + CACHE_MARGIN);
    }

    private void ProcessPending()
    {
        int built = 0;
        while (built < _chunksPerFrame && _pending.Count > 0)
        {
            var coord = _pending[0];
            _pending.RemoveAt(0);   // 최대 49개라 앞에서 빼도 비용이 작다

            // 큐에 넣은 뒤 플레이어가 움직였다면 이미 필요 없는 좌표일 수 있다
            if (!_neededCache.Contains(coord) || _loaded.ContainsKey(coord)) continue;

            Load(coord);
            built++;
        }
    }

    private void Load(Vector2Int coord)
    {
        ChunkData data = _world.GetChunk(coord);
        if (data == null) { Debug.LogWarning($"[WorldStreamingManager] {coord} 없음"); return; }

        ChunkInstance chunk = _pool.Count > 0 ? _pool.Dequeue() : Instantiate(_chunkPrefab);
        // 순서: 위치 → 활성화 → 메시. 꺼진 상태에서 만들면 재사용 청크의 콜라이더가 비어 바닥이 뚫린다(ChunkInstance 참고).
        // 한 호출 안에서 끝나므로 이전 좌표의 메시가 화면에 보이는 프레임은 없다.
        chunk.transform.position = ChunkUtils.ChunkToWorld(coord);
        chunk.gameObject.SetActive(true);
        chunk.BuildMesh(data, _world.GetNeighbors(coord));

        _loaded[coord] = chunk;
        BuildingRegistry.SetChunkVisible(coord, true);
    }

    private void Unload(Vector2Int coord)
    {
        if (!_loaded.TryGetValue(coord, out var chunk)) return;
        BuildingRegistry.SetChunkVisible(coord, false);   // 건물은 계속 틱 — 지형 없는 곳에 떠 보이지 않게만
        chunk.gameObject.SetActive(false);
        _pool.Enqueue(chunk);
        _loaded.Remove(coord);
    }

    protected override void OnDestroy()
    {
        if (_world != null) _world.BlockChanged -= OnBlockChanged;
        // 중복으로 생겼다가 파괴되는 사본이 공유 중인 SaveSystem 리더를 닫지 않도록 원본일 때만 닫는다
        if (Instance == this) SaveSystem.Instance?.Close();
        base.OnDestroy();
    }
}
