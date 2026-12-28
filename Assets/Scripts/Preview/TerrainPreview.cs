using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// 지형이 생성되는 과정을 눈으로 보는 미리보기 도구. 세이브(world.bin)를 거치지 않는다.
/// </summary>
/// <remarks>
/// 게임과 같은 코드를 그대로 쓴다.
///  - 높이: <see cref="ChunkGenerator.Generate"/>
///  - 메시: <see cref="ChunkInstance.BuildMesh"/>
///  - 색칠: <see cref="ChunkPainter"/> + <see cref="TerrainPalette"/> (게임 Chunk 프리팹과 같은 컴포넌트)
///  - 시드 · 평지 중심 · 생성 순서(가운데부터): <see cref="WorldPreGenerator.SpawnPoint"/>, <see cref="WorldPreGenerator.BuildCoordList"/>
///  - 광맥: <see cref="ChunkGenerator.GetOreDistribution"/>
/// 그래서 같은 시드·맵 크기면 실제 새 게임과 같은 지형·같은 색이 나온다.
/// 미리보기만의 기능은 표시 모드 전환(높이/광맥/단색)과 솟아오르는 연출, 진행 제어다.
/// </remarks>
public class TerrainPreview : MonoBehaviour
{
    [Header("월드 — WorldPreGenerator와 같은 의미")]
    [SerializeField]          private float _seed;
    [SerializeField]          private bool  _randomSeedOnStart;
    [SerializeField, Min(1)]  private int   _mapWidth  = 8;
    [SerializeField, Min(1)]  private int   _mapHeight = 8;

    [Header("진행 속도 — 천천히 보고 싶으면 간격을 늘린다")]
    [SerializeField, Min(1)]  private int   _chunksPerStep = 1;
    [SerializeField, Min(0f)] private float _stepInterval  = 0.05f;
    [Tooltip("청크가 바닥에서 솟아오르는 연출 시간(초). 0이면 바로 나타난다.")]
    [SerializeField, Min(0f)] private float _riseDuration  = 0.4f;

    [Header("표시")]
    [SerializeField] private ChunkPainter.Mode _viewMode = ChunkPainter.Mode.Height;
    [Tooltip("게임의 Chunk 프리팹(Tools › Terrain › Chunk 프리팹 만들기). 비워 두면 같은 구성을 코드로 만든다.")]
    [SerializeField] private ChunkInstance  _chunkPrefab;
    [Tooltip("비워 두면 Standard 셰이더로 만든다. 프리팹을 쓰면 프리팹의 머티리얼을 쓴다.")]
    [SerializeField] private Material       _material;
    [Tooltip("비워 두면 프리팹의 팔레트, 그것도 없으면 TerrainPalette.Default를 쓴다.")]
    [SerializeField] private TerrainPalette _palette;
    [SerializeField] private bool _autoFrameCamera = true;
    [SerializeField] private bool _showGui         = true;

    private class Built
    {
        public ChunkInstance chunk;
        public ChunkPainter  painter;
        public float         bornTime;
    }

    private readonly List<Vector2Int>              _pending = new();
    private readonly Dictionary<Vector2Int, Built> _built   = new();
    private readonly List<Built>                   _rising  = new();
    // 경계 면을 가리려면 이웃 청크의 높이도 필요하다 — 미리 만든 이웃은 자기 차례에 그대로 쓴다
    private readonly Dictionary<Vector2Int, ChunkData> _data = new();
    private readonly Stopwatch                     _sw = new();

    private Material          _runtimeMaterial;   // 직접 만든 것만 파괴한다
    private ChunkPainter.Mode _paintedMode;
    private Vector3           _spawn;
    private float             _nextStepTime;
    private bool              _paused;
    private int               _total;
    private double            _generateMs, _meshMs, _paintMs;

    /// <summary>실제로 칠하는 팔레트 — GUI 범례도 이것을 쓴다.</summary>
    private TerrainPalette ActivePalette
    {
        get
        {
            if (_palette != null) return _palette;
            if (_chunkPrefab != null && _chunkPrefab.TryGetComponent(out ChunkPainter p)) return p.Palette;
            return TerrainPalette.Default;
        }
    }

    // ── 수명 ─────────────────────────────────────────────────

    private void Awake()
    {
        _paintedMode = _viewMode;
        if (_chunkPrefab == null && _material == null)
        {
            var shader = Shader.Find("Standard");
            if (shader == null) Debug.LogWarning("[TerrainPreview] Standard 셰이더가 없습니다 — _material을 지정하세요.", this);
            else _runtimeMaterial = new Material(shader) { name = "TerrainPreview (runtime)" };
        }
    }

    private void Start()
    {
        if (_randomSeedOnStart) _seed = NewSeed();
        Restart();
    }

    private void OnDestroy()
    {
        ClearAll();
        if (_runtimeMaterial != null) Destroy(_runtimeMaterial);
    }

    private void OnValidate()
    {
        // 인스펙터에서 팔레트를 바꾸면 다음 프레임에 다시 칠한다.
        // (팔레트 에셋 안의 색을 바꿨을 때는 V로 모드를 돌리거나 Space로 다시 생성)
        if (!Application.isPlaying) return;
        _paintedMode = (ChunkPainter.Mode)(-1);
    }

    private void Update()
    {
        HandleInput();
        if (_viewMode != _paintedMode) RepaintAll();
        AnimateRise();

        if (_pending.Count == 0 || _paused || Time.time < _nextStepTime) return;
        _nextStepTime = Time.time + _stepInterval;
        Step();
    }

    // ── 생성 ─────────────────────────────────────────────────

    /// <summary>지금까지 만든 청크를 지우고 현재 시드로 처음부터 다시 생성한다.</summary>
    public void Restart()
    {
        ClearAll();

        // WorldPreGenerator.GenerateAll과 같은 준비 — 그래서 같은 지형이 나온다
        _spawn = WorldPreGenerator.SpawnPoint(_mapWidth, _mapHeight);
        ChunkGenerator.SetSeed(_seed);
        ChunkGenerator.SetFlatCenter(new Vector2(_spawn.x, _spawn.z));

        _pending.AddRange(WorldPreGenerator.BuildCoordList(_mapWidth, _mapHeight));
        _total        = _pending.Count;
        _generateMs   = _meshMs = _paintMs = 0;
        _nextStepTime = 0f;

        if (_autoFrameCamera) FrameCamera();
    }

    /// <summary>대기 중인 청크를 _chunksPerStep개 만든다. 일시정지 중에도 N키로 한 단계씩 진행할 수 있다.</summary>
    private void Step()
    {
        for (int i = 0; i < _chunksPerStep && _pending.Count > 0; i++)
        {
            var coord = _pending[0];
            _pending.RemoveAt(0);
            BuildChunk(coord);
        }
    }

    private void BuildChunk(Vector2Int coord)
    {
        _sw.Restart();
        ChunkData data = GetData(coord);
        var neighbors  = new ChunkNeighbors(
            GetData(coord + Vector2Int.left), GetData(coord + Vector2Int.right),
            GetData(coord + Vector2Int.down), GetData(coord + Vector2Int.up));
        _generateMs += _sw.Elapsed.TotalMilliseconds;

        var (chunk, painter) = CreateChunkObject(coord);
        painter.PaintMode = _viewMode;
        if (_palette != null) painter.Palette = _palette;

        // WorldStreamingManager.Load와 같은 순서: 위치 → 활성화 → 메시(+색칠)
        chunk.transform.position = ChunkUtils.ChunkToWorld(coord);
        chunk.gameObject.SetActive(true);
        _sw.Restart();
        chunk.BuildMesh(data, neighbors);
        _meshMs += _sw.Elapsed.TotalMilliseconds;

        var built = new Built { chunk = chunk, painter = painter, bornTime = Time.time };
        _built[coord] = built;

        if (_riseDuration > 0f)
        {
            chunk.transform.localScale = new Vector3(1f, 0.01f, 1f);
            _rising.Add(built);
        }
    }

    /// <summary>청크의 높이. 처음 물어볼 때 만든다. 맵 밖이면 null.</summary>
    private ChunkData GetData(Vector2Int c)
    {
        if (c.x < 0 || c.y < 0 || c.x >= _mapWidth || c.y >= _mapHeight) return null;
        if (!_data.TryGetValue(c, out var data)) _data[c] = data = ChunkGenerator.Generate(c);
        return data;
    }

    private (ChunkInstance chunk, ChunkPainter painter) CreateChunkObject(Vector2Int coord)
    {
        ChunkInstance chunk;
        if (_chunkPrefab != null)
        {
            chunk = Instantiate(_chunkPrefab, transform);
        }
        else
        {
            // RequireComponent가 MeshRenderer를 먼저 붙인 뒤 ChunkInstance.Awake가 돈다
            var go = new GameObject();
            go.transform.SetParent(transform, false);
            chunk = go.AddComponent<ChunkInstance>();
            var material = _material != null ? _material : _runtimeMaterial;
            if (material != null) go.GetComponent<MeshRenderer>().sharedMaterial = material;
        }

        // 색칠이 없는 프리팹이어도 미리보기는 칠한다. ChunkInstance.BuildMesh가 이 컴포넌트를 찾아 부른다.
        if (!chunk.TryGetComponent(out ChunkPainter painter))
            painter = chunk.gameObject.AddComponent<ChunkPainter>();

        chunk.gameObject.name = $"Chunk {coord}";
        chunk.gameObject.SetActive(false);
        return (chunk, painter);
    }

    private void AnimateRise()
    {
        for (int i = _rising.Count - 1; i >= 0; i--)
        {
            var b = _rising[i];
            float t = Mathf.Clamp01((Time.time - b.bornTime) / _riseDuration);
            b.chunk.transform.localScale = new Vector3(1f, Mathf.Max(0.01f, Mathf.SmoothStep(0f, 1f, t)), 1f);
            if (t >= 1f) _rising.RemoveAt(i);
        }
    }

    private void ClearAll()
    {
        // 메시는 ChunkInstance.OnDestroy가 지운다. 색상표 텍스처는 팔레트의 것이라 지우지 않는다
        foreach (var b in _built.Values)
            if (b.chunk != null) Destroy(b.chunk.gameObject);
        _built.Clear();
        _rising.Clear();
        _pending.Clear();
        _data.Clear();
    }

    // ── 색칠 ─────────────────────────────────────────────────

    private void RepaintAll()
    {
        _paintedMode = _viewMode;
        _sw.Restart();
        foreach (var b in _built.Values)
        {
            if (b.painter == null) continue;
            b.painter.PaintMode = _viewMode;
            if (_palette != null) b.painter.Palette = _palette;
            b.chunk.Rebuild();   // 색은 메시의 UV에 있다
        }
        _paintMs = _built.Count == 0 ? 0 : _sw.Elapsed.TotalMilliseconds / _built.Count;
    }

    // ── 입력 · 카메라 ────────────────────────────────────────

    private void HandleInput()
    {
        if (Input.GetKeyDown(KeyCode.Space)) Restart();
        if (Input.GetKeyDown(KeyCode.R))     { _seed = NewSeed(); Restart(); }
        if (Input.GetKeyDown(KeyCode.V))     _viewMode = (ChunkPainter.Mode)(((int)_viewMode + 1) % 3);
        if (Input.GetKeyDown(KeyCode.P))     _paused = !_paused;
        if (Input.GetKeyDown(KeyCode.N) && _paused) Step();
        if (Input.GetKeyDown(KeyCode.F))     while (_pending.Count > 0) Step();   // 남은 청크를 한 번에
        if (Input.GetKeyDown(KeyCode.G))     _showGui = !_showGui;
    }

    private static float NewSeed() => Random.Range(0, 100000);

    private void FrameCamera()
    {
        var cam = Camera.main;
        if (cam == null) return;
        float extent = Mathf.Max(_mapWidth, _mapHeight) * ChunkUtils.CHUNK_SIZE;
        var   target = _spawn + Vector3.up * 5f;
        cam.transform.position = target + new Vector3(0f, extent * 0.55f, -extent * 0.7f);
        cam.transform.LookAt(target);
        if (cam.farClipPlane < extent * 3f) cam.farClipPlane = extent * 3f;
    }

    // ── 표시 ─────────────────────────────────────────────────

    private void OnGUI()
    {
        if (!_showGui) return;
        var white = Texture2D.whiteTexture;   // 내장 텍스처 — 파괴하지 않는다

        int built = _total - _pending.Count;
        GUILayout.BeginArea(new Rect(10, 10, 380, 330), GUI.skin.box);
        GUILayout.Label($"<b>지형 미리보기</b>   시드 {_seed}   맵 {_mapWidth}×{_mapHeight} 청크", Rich);
        GUILayout.Label($"진행 {built}/{_total} ({(_total == 0 ? 0 : 100f * built / _total):0}%)" +
                        (_paused ? "   ⏸ 일시정지" : _pending.Count == 0 ? "   ✔ 완료" : ""));

        var bar = GUILayoutUtility.GetRect(360, 8);
        GUI.color = new Color(1f, 1f, 1f, 0.2f); GUI.DrawTexture(bar, white);
        GUI.color = new Color(0.4f, 0.8f, 1f);   GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * (_total == 0 ? 0 : (float)built / _total), bar.height), white);
        GUI.color = Color.white;

        if (built > 0)
            GUILayout.Label($"청크당 평균  높이 {_generateMs / built:0.00}ms · 메시+색칠 {_meshMs / built:0.00}ms" +
                            (_paintMs > 0 ? $" · 다시 칠하기 {_paintMs:0.00}ms" : ""));
        GUILayout.Label($"표시: {ModeName(_viewMode)}   팔레트: {ActivePalette.name}");

        if (_viewMode == ChunkPainter.Mode.Ore)
            foreach (var ore in ActivePalette.OreColors)
            {
                GUI.color = ore.color;
                GUILayout.Label($"■ {ore.oreId}");
            }
        GUI.color = Color.white;

        GUILayout.Label("Space 다시 생성 · R 새 시드 · V 표시 전환 · P 일시정지 · N 한 단계 · F 전부 · G 숨김\n" +
                        "카메라: 우클릭 회전 · WASD 이동 · Q/E 아래/위 · Shift 빠르게 · 휠 앞뒤");
        GUILayout.EndArea();
    }

    private static GUIStyle s_rich;
    private static GUIStyle Rich => s_rich ??= new GUIStyle(GUI.skin.label) { richText = true };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => s_rich = null;   // 이전 플레이의 GUI.skin을 붙잡지 않게

    private static string ModeName(ChunkPainter.Mode m) => m switch
    {
        ChunkPainter.Mode.Height => "높이 (낮음 → 높음)",
        ChunkPainter.Mode.Ore    => "광맥 (칸마다 확률이 가장 높은 광물, 진할수록 확률 높음)",
        _                        => "단색 (조명만)",
    };

    private void OnDrawGizmos()
    {
        if (!Application.isPlaying) return;

        // 맵 경계
        float w = _mapWidth * ChunkUtils.CHUNK_SIZE, h = _mapHeight * ChunkUtils.CHUNK_SIZE;
        Gizmos.color = Color.white;
        Gizmos.DrawWireCube(new Vector3(w / 2f, 0f, h / 2f), new Vector3(w, 0f, h));

        // 평지 존(높이 0)과 전이 구간
        DrawCircle(_spawn, ChunkGenerator.FLAT_RADIUS,       Color.green);
        DrawCircle(_spawn, ChunkGenerator.TRANSITION_RADIUS, Color.yellow);

        // 다음에 만들 청크
        if (_pending.Count > 0)
        {
            var next = ChunkUtils.ChunkToWorld(_pending[0]);
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(next + new Vector3(ChunkUtils.CHUNK_SIZE / 2f, 0f, ChunkUtils.CHUNK_SIZE / 2f),
                                new Vector3(ChunkUtils.CHUNK_SIZE, 1f, ChunkUtils.CHUNK_SIZE));
        }
    }

    private static void DrawCircle(Vector3 center, float radius, Color color)
    {
        const int segments = 48;
        Gizmos.color = color;
        var prev = center + new Vector3(radius, 0.2f, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a    = i * Mathf.PI * 2f / segments;
            var   next = center + new Vector3(Mathf.Cos(a) * radius, 0.2f, Mathf.Sin(a) * radius);
            Gizmos.DrawLine(prev, next);
            prev = next;
        }
    }
}
