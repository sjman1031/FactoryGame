using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 게임용 Chunk 프리팹과 그 재료(팔레트·머티리얼)를 만든다. Tools › Terrain › Chunk 프리팹 만들기.
/// 프리팹 YAML을 손으로 쓰지 않고 에디터 API로 만들어서, 구성이 코드에 기록되고 언제든 다시 만들 수 있다.
/// </summary>
/// <remarks>
/// 구성: MeshFilter + MeshRenderer(Terrain 머티리얼) + MeshCollider + ChunkPainter(TerrainPalette) + ChunkInstance, 레이어 Ground.
/// 팔레트·머티리얼은 이미 있으면 그대로 쓴다 — 사용자가 고친 색을 덮어쓰지 않는다.
/// 프리팹은 이미 있으면 덮어쓸지 묻는다(GUID는 유지되므로 씬의 참조는 끊기지 않는다).
/// </remarks>
public static class ChunkPrefabCreator
{
    private const string PREFAB_PATH   = "Assets/Prefabs/Chunk.prefab";
    private const string MATERIAL_PATH = "Assets/Materials/Terrain.mat";
    private const string PALETTE_PATH  = "Assets/Data/TerrainPalette.asset";

    [MenuItem("Tools/Terrain/Chunk 프리팹 만들기")]
    public static void Create()
    {
        try
        {
            if (File.Exists(PREFAB_PATH) &&
                !EditorUtility.DisplayDialog("Chunk 프리팹",
                    $"{PREFAB_PATH}이(가) 이미 있습니다. 다시 만들까요?\n(GUID는 유지되어 씬의 연결은 그대로입니다)",
                    "다시 만들기", "취소"))
                return;

            var palette  = LoadOrCreatePalette();
            var material = LoadOrCreateMaterial();
            var prefab   = BuildPrefab(palette, material);

            EditorGUIUtility.PingObject(prefab);
            Selection.activeObject = prefab;
            Debug.Log($"[ChunkPrefabCreator] {PREFAB_PATH} 생성 완료. " +
                      "MainScene의 WorldStreamingManager._chunkPrefab과 TerrainPreview._chunkPrefab에 연결하세요.", prefab);
        }
        catch (System.Exception e)
        {
            // 에디터 도구는 예외가 나면 조용히 실패한 것처럼 보인다 — 반드시 알린다 (CLAUDE.md 8절)
            Debug.LogError($"[ChunkPrefabCreator] 실패: {e}");
            EditorUtility.DisplayDialog("Chunk 프리팹", $"만들지 못했습니다.\n{e.Message}", "확인");
        }
    }

    private static TerrainPalette LoadOrCreatePalette()
    {
        var palette = AssetDatabase.LoadAssetAtPath<TerrainPalette>(PALETTE_PATH);
        if (palette != null) return palette;

        EnsureFolder(PALETTE_PATH);
        palette = ScriptableObject.CreateInstance<TerrainPalette>();   // 필드 기본값 = 미리보기에서 쓰던 색
        AssetDatabase.CreateAsset(palette, PALETTE_PATH);
        return palette;
    }

    private static Material LoadOrCreateMaterial()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(MATERIAL_PATH);
        if (material != null) return material;

        // 미리보기가 런타임에 만들던 것과 같은 Standard 머티리얼. 색은 ChunkPainter가 _MainTex로 넣는다.
        var shader = Shader.Find("Standard");
        if (shader == null) throw new System.InvalidOperationException("Standard 셰이더를 찾지 못했습니다.");

        EnsureFolder(MATERIAL_PATH);
        material = new Material(shader) { name = "Terrain" };
        material.SetFloat("_Glossiness", 0f);   // 지형이 번들거리지 않게
        AssetDatabase.CreateAsset(material, MATERIAL_PATH);
        return material;
    }

    private static GameObject BuildPrefab(TerrainPalette palette, Material material)
    {
        EnsureFolder(PREFAB_PATH);

        var go = new GameObject("Chunk");
        try
        {
            go.AddComponent<MeshFilter>();
            go.AddComponent<MeshRenderer>().sharedMaterial = material;
            go.AddComponent<MeshCollider>();

            var painter = go.AddComponent<ChunkPainter>();
            painter.Palette = palette;
            go.AddComponent<ChunkInstance>();

            int ground = LayerMask.NameToLayer(ChunkInstance.GROUND_LAYER);
            if (ground >= 0) go.layer = ground;
            else Debug.LogWarning($"[ChunkPrefabCreator] '{ChunkInstance.GROUND_LAYER}' 레이어가 없습니다 — " +
                                  "Tags and Layers에 추가하세요. (실행 중에는 ChunkInstance가 다시 지정합니다)");

            var prefab = PrefabUtility.SaveAsPrefabAsset(go, PREFAB_PATH, out bool success);
            if (!success || prefab == null) throw new IOException($"{PREFAB_PATH} 저장 실패");
            return prefab;
        }
        finally
        {
            Object.DestroyImmediate(go);   // 씬에 임시 오브젝트를 남기지 않는다
        }
    }

    /// <summary>"Assets/A/B/x.asset"의 폴더 A/B를 AssetDatabase로 만든다(.meta도 Unity가 만든다).</summary>
    private static void EnsureFolder(string assetPath)
    {
        string folder = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
        if (string.IsNullOrEmpty(folder) || AssetDatabase.IsValidFolder(folder)) return;

        string parent = "Assets";
        foreach (var part in folder.Substring("Assets/".Length).Split('/'))
        {
            string next = $"{parent}/{part}";
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(parent, part);
            parent = next;
        }
    }
}
