using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SimpleJSON;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

/// <summary>
/// Converts the materials that glTFast imported from a .glb/.gltf file to HDRP/Lit materials.
///  - Assets/Cad2Render/Convert glTF Materials to HDRP Lit : run on a selected .glb/.gltf in the Project window.
///    Writes <name>_HDRP/Materials, <name>_HDRP/Textures and a prefab variant <name>_HDRP.prefab using the new materials.
///  - GameObject/Cad2Render/Apply converted HDRP Lit materials : swaps the glTF materials on the selected scene
///    objects (and their children) for the converted ones.
///
/// Material values are read from the glTF json (UV sets, factors, extensions); textures are taken from glTFast.
/// HDRP/Lit differs from the glTF shaders in a few ways that are handled here:
///  - Vertex colors (COLOR_0) are not supported by Lit. They are multiplied into the base color. A material that is
///    used with different vertex colors gets one variant per color (name_RRGGBBAA).
///  - Lit samples base, mask and normal map with one UV set and tiling. The first texture (base, metallic-roughness,
///    normal, occlusion) decides it. A metallic-roughness map on another UV set/tiling is replaced by its average value,
///    a normal map on another UV set/tiling goes into the detail map, which has its own UV set and tiling.
///  - Lit only has UV0-UV3. Like glTFast, texture coordinates above that fall back to UV0.
/// Running the conversion again updates the existing materials in place, so references to them are kept.
/// </summary>
public static class GltfToHDRPLitConverter
{
    const string ConvertMenu = "Assets/Cad2Render/Convert glTF Materials to HDRP Lit";
    const string ApplyMenu = "GameObject/Cad2Render/Apply converted HDRP Lit materials";
    const string LogPrefix = "[glTF -> HDRP Lit] ";

    enum TextureUsage { Color, Normal, Mask, DetailNormal }

    // one texture reference of a glTF material
    class TexRef
    {
        public Texture texture;
        public int uv;          // UV set used by HDRP (0-3)
        public Vector4 st;      // scale (xy) and offset (zw), as computed by glTFast (incl. flip and KHR_texture_transform)
        public float scale = 1; // normal scale / occlusion strength

        public bool SameMapping(TexRef other) =>
            other != null && uv == other.uv && (st - other.st).sqrMagnitude < 1e-8f;
    }

    // ---------------------------------------------------------------- menu items

    [MenuItem(ConvertMenu, true)]
    static bool ValidateConvert() => Selection.objects.Any(o => IsGltf(AssetDatabase.GetAssetPath(o)));

    [MenuItem(ConvertMenu)]
    static void ConvertSelected()
    {
        foreach (var obj in Selection.objects)
        {
            string path = AssetDatabase.GetAssetPath(obj);
            if (IsGltf(path))
                Convert(path);
        }
    }

    [MenuItem(ApplyMenu, true)]
    static bool ValidateApply() => Selection.gameObjects.Length > 0;

    [MenuItem(ApplyMenu)]
    static void ApplySelected()
    {
        int swapped = 0;
        var cache = new Dictionary<string, ModelInfo>();
        foreach (var go in Selection.gameObjects)
            swapped += ApplyConvertedMaterials(go, true, cache);
        Debug.Log(LogPrefix + $"Replaced {swapped} material slot(s) on the selection.");
    }

    // ---------------------------------------------------------------- conversion

    public static void Convert(string gltfPath)
    {
        Shader lit = Shader.Find("HDRP/Lit");
        if (lit == null)
        {
            Debug.LogError(LogPrefix + "HDRP/Lit shader not found.");
            return;
        }

        var info = ModelInfo.Load(gltfPath);
        if (info.baseNames.Count == 0)
        {
            Debug.LogWarning(LogPrefix + $"No materials found in {gltfPath}. Make sure it is imported with glTFast.");
            return;
        }

        string outDir = GetOutputDir(gltfPath);
        string matDir = outDir + "/Materials";
        string texDir = outDir + "/Textures";
        Directory.CreateDirectory(matDir);
        Directory.CreateDirectory(texDir);

        var textureCache = new Dictionary<string, Texture2D>();
        var averageCache = new Dictionary<Texture, Color>();
        var variants = info.AllVariants().ToList();
        int index = 0, count = 0;
        try
        {
            foreach (var (src, vertexColor) in variants)
            {
                string name = info.VariantName(src, vertexColor);
                EditorUtility.DisplayProgressBar("glTF -> HDRP Lit", name, (float)index++ / variants.Count);
                JSONNode json = info.GetJson(src);
                if (json == null)
                    Debug.LogWarning(LogPrefix + $"Material '{src.name}' not found in the glTF json, only glTFast values are used.");
                ConvertMaterial(src, json, vertexColor, info.UnwrapUV(src), name, lit, matDir, texDir, textureCache, averageCache);
                count++;
            }
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
        AssetDatabase.SaveAssets();

        string prefabPath = CreatePrefab(gltfPath, info);
        Debug.Log(LogPrefix + $"Converted {count} material(s) to {matDir}" + (prefabPath != null ? $", prefab: {prefabPath}" : ""));
    }

    static void ConvertMaterial(Material src, JSONNode json, Color vertexColor, int unwrapUV, string name, Shader lit, string matDir, string texDir,
                                Dictionary<string, Texture2D> textureCache, Dictionary<Texture, Color> averageCache)
    {
        json = json ?? new JSONObject();
        JSONNode pbr = json["pbrMetallicRoughness"];
        JSONNode ext = json["extensions"];

        var mat = new Material(lit) { name = name };

        TexRef baseTex = GetTexRef(src, json, pbr["baseColorTexture"], "baseColorTexture");
        TexRef mrTex = GetTexRef(src, json, pbr["metallicRoughnessTexture"], "metallicRoughnessTexture");
        TexRef normalTex = GetTexRef(src, json, json["normalTexture"], "normalTexture");
        TexRef occTex = GetTexRef(src, json, json["occlusionTexture"], "occlusionTexture");
        TexRef emissiveTex = GetTexRef(src, json, json["emissiveTexture"], "emissiveTexture");
        if (normalTex != null) normalTex.scale = ReadFloat(json["normalTexture"]["scale"], 1f);
        if (occTex != null) occTex.scale = ReadFloat(json["occlusionTexture"]["strength"], 1f);

        // the base color texture decides the UV set and tiling of the main maps
        TexRef primary = baseTex;
        if (primary == null && unwrapUV >= 0)
        {
            // No base color texture: the base map is free. Defects are drawn into it (and annotated with the same mapping),
            // so use a UV set that is an unwrap without tiling instead of e.g. a tiled flake/roughness texture.
            primary = new[] { mrTex, normalTex, occTex }.FirstOrDefault(t => t != null && t.uv == unwrapUV
                          && Mathf.Abs(Mathf.Abs(t.st.x) - 1f) < 1e-4f && Mathf.Abs(Mathf.Abs(t.st.y) - 1f) < 1e-4f)
                      ?? new TexRef { uv = unwrapUV, st = new Vector4(1, -1, 0, 1) }; // glTFast flips V of all textures
        }
        primary = primary ?? mrTex ?? normalTex ?? occTex;
        bool mrInMask = mrTex != null && mrTex.SameMapping(primary);
        bool occInMask = occTex != null && occTex.SameMapping(primary);
        bool normalInMain = normalTex != null && normalTex.SameMapping(primary);

        // ---- base color (glTF: factor * texture * vertex color, all linear)
        Color baseColor = ReadColor(pbr["baseColorFactor"], Color.white) * vertexColor;
        if (baseTex != null)
            mat.SetTexture("_BaseColorMap", ExportTexture(baseTex.texture, null, TextureUsage.Color, texDir, textureCache));
        mat.SetColor("_BaseColor", LinearToColorProperty(baseColor));
        if (primary != null)
        {
            mat.SetTextureScale("_BaseColorMap", new Vector2(primary.st.x, primary.st.y));
            mat.SetTextureOffset("_BaseColorMap", new Vector2(primary.st.z, primary.st.w));
            mat.SetFloat("_UVBase", primary.uv);
            mat.SetVector("_UVMappingMask", UVMask(primary.uv));
        }

        // ---- metallic / roughness / occlusion -> mask map (R metallic, G AO, B detail mask, A smoothness)
        float metallic = ReadFloat(pbr["metallicFactor"], 1f);
        float roughness = ReadFloat(pbr["roughnessFactor"], 1f);
        if (mrTex != null && !mrInMask)
        {
            // map on another UV set/tiling: use its average value (G roughness, B metallic)
            Color avg = AverageColor(mrTex.texture, averageCache);
            roughness *= avg.g;
            metallic *= avg.b;
        }
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", 1f - roughness);
        if (mrInMask || occInMask)
        {
            mat.SetTexture("_MaskMap", ExportTexture(mrInMask ? mrTex.texture : null, occInMask ? occTex.texture : null,
                                                     TextureUsage.Mask, texDir, textureCache));
            // HDRP: value = lerp(remapMin, remapMax, channel). The glTF factors go into the remap ranges.
            mat.SetFloat("_MetallicRemapMin", 0f);
            mat.SetFloat("_MetallicRemapMax", metallic);
            // with a metallic-roughness map A = 1 - roughnessTex, so 1 - roughnessTex * roughness = lerp(1 - roughness, 1, A); otherwise A = 1
            mat.SetFloat("_SmoothnessRemapMin", mrInMask ? 1f - roughness : 0f);
            mat.SetFloat("_SmoothnessRemapMax", mrInMask ? 1f : 1f - roughness);
            float occStrength = occInMask ? occTex.scale : 1f;
            mat.SetFloat("_AORemapMin", 1f - occStrength);
            mat.SetFloat("_AORemapMax", 1f);
        }

        // ---- normal map, in the detail map when it uses another UV set/tiling
        if (normalTex != null && normalInMain)
        {
            mat.SetTexture("_NormalMap", ExportTexture(normalTex.texture, null, TextureUsage.Normal, texDir, textureCache));
            mat.SetFloat("_NormalScale", normalTex.scale);
        }
        else if (normalTex != null)
        {
            mat.SetTexture("_DetailMap", ExportTexture(normalTex.texture, null, TextureUsage.DetailNormal, texDir, textureCache));
            mat.SetTextureScale("_DetailMap", new Vector2(normalTex.st.x, normalTex.st.y));
            mat.SetTextureOffset("_DetailMap", new Vector2(normalTex.st.z, normalTex.st.w));
            mat.SetFloat("_UVDetail", normalTex.uv);
            mat.SetVector("_UVDetailsMappingMask", UVMask(normalTex.uv));
            mat.SetFloat("_DetailNormalScale", Mathf.Clamp(normalTex.scale, 0f, 2f));
            mat.SetFloat("_DetailAlbedoScale", 0f);
            mat.SetFloat("_DetailSmoothnessScale", 0f);
        }

        // ---- emission (own UV set and tiling in HDRP)
        Color emissive = ReadColor(json["emissiveFactor"], Color.black);
        emissive *= ReadFloat(ext["KHR_materials_emissive_strength"]["emissiveStrength"], 1f);
        emissive.a = 1f;
        if (emissiveTex != null)
        {
            mat.SetTexture("_EmissiveColorMap", ExportTexture(emissiveTex.texture, null, TextureUsage.Color, texDir, textureCache));
            mat.SetTextureScale("_EmissiveColorMap", new Vector2(emissiveTex.st.x, emissiveTex.st.y));
            mat.SetTextureOffset("_EmissiveColorMap", new Vector2(emissiveTex.st.z, emissiveTex.st.w));
            mat.SetFloat("_UVEmissive", emissiveTex.uv);
            mat.SetVector("_UVMappingMaskEmissive", UVMask(emissiveTex.uv));
        }

        // ---- clear coat (car paint)
        float clearcoat = ReadFloat(ext["KHR_materials_clearcoat"]["clearcoatFactor"], 0f);
        if (clearcoat > 0f)
            mat.SetFloat("_CoatMask", Mathf.Clamp01(clearcoat));

        // ---- surface options
        string alphaMode = json["alphaMode"] != null && json["alphaMode"].IsString ? json["alphaMode"].Value : "OPAQUE";
        float transmission = ReadFloat(ext["KHR_materials_transmission"]["transmissionFactor"], 0f);
        bool transparent = alphaMode == "BLEND" || transmission > 0f;
        bool alphaClip = alphaMode == "MASK";
        bool doubleSided = json["doubleSided"] != null && json["doubleSided"].AsBool;
        if (transmission > 0f)
        {
            // Lit has no thin transmission, approximate it with alpha
            baseColor.a = Mathf.Min(baseColor.a, 1f - transmission);
            mat.SetColor("_BaseColor", LinearToColorProperty(baseColor));
        }

        mat.SetFloat("_SurfaceType", transparent ? 1f : 0f);
        mat.SetFloat("_BlendMode", 0f); // alpha blending
        mat.SetFloat("_EnableBlendModePreserveSpecularLighting", 1f);
        mat.SetFloat("_DoubleSidedEnable", doubleSided ? 1f : 0f);
        HDMaterial.SetAlphaClipping(mat, alphaClip);
        if (alphaClip)
            HDMaterial.SetAlphaCutoff(mat, ReadFloat(json["alphaCutoff"], 0.5f));

        HDMaterial.SetUseEmissiveIntensity(mat, false);
        HDMaterial.SetEmissiveColor(mat, emissive);
        HDMaterial.ValidateMaterial(mat); // sets up keywords, render queue and passes

        // create or update in place (keeps the GUID so existing references stay valid)
        string path = $"{matDir}/{name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            EditorUtility.CopySerialized(mat, existing);
            existing.name = name;
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mat);
        }
        else
            AssetDatabase.CreateAsset(mat, path);
    }

    // Texture of the glTFast material, with the UV set from the json and the tiling glTFast computed.
    static TexRef GetTexRef(Material src, JSONNode json, JSONNode texInfo, string property)
    {
        if (!src.HasProperty(property))
            return null;
        Texture tex = src.GetTexture(property);
        if (tex == null)
            return null;

        int texCoord = texInfo != null && texInfo.IsObject ? ReadInt(texInfo["texCoord"], 0) : 0;
        JSONNode transform = texInfo != null ? texInfo["extensions"]["KHR_texture_transform"] : null;
        if (transform != null && transform.IsObject && transform.HasKey("texCoord"))
            texCoord = transform["texCoord"].AsInt;

        string stProperty = property + "_ST";
        Vector4 st = src.HasProperty(stProperty)
            ? src.GetVector(stProperty)
            : new Vector4(src.GetTextureScale(property).x, src.GetTextureScale(property).y, src.GetTextureOffset(property).x, src.GetTextureOffset(property).y);

        // Lit supports UV0-UV3, glTFast falls back to UV0 for sets it does not support
        return new TexRef { texture = tex, uv = texCoord <= 3 ? texCoord : 0, st = st };
    }

    static Vector4 UVMask(int uv) => new Vector4(uv == 0 ? 1 : 0, uv == 1 ? 1 : 0, uv == 2 ? 1 : 0, uv == 3 ? 1 : 0);

    // Color properties are stored in gamma space and converted to linear by Unity.
    static Color LinearToColorProperty(Color linear)
    {
        var gamma = new Color(Mathf.Clamp01(linear.r), Mathf.Clamp01(linear.g), Mathf.Clamp01(linear.b), 1f).gamma;
        gamma.a = Mathf.Clamp01(linear.a);
        return gamma;
    }

    // ---------------------------------------------------------------- textures

    // The glTFast textures are not readable, so they are copied through a render texture.
    // For the mask map, 'second' is the occlusion texture and 'tex' the metallic-roughness texture (either can be null).
    static Texture2D ExportTexture(Texture tex, Texture second, TextureUsage usage, string texDir, Dictionary<string, Texture2D> cache)
    {
        string key = $"{usage}_{(tex != null ? tex.GetInstanceID() : 0)}_{(second != null ? second.GetInstanceID() : 0)}";
        if (cache.TryGetValue(key, out var cached))
            return cached;

        Texture main = tex != null ? tex : second;
        string baseName = SanitizeName(string.IsNullOrEmpty(main.name) ? "texture" : main.name);
        if (usage == TextureUsage.Mask)
            baseName += second != null && tex != null ? "_ao_mask" : "_mask";
        else if (usage == TextureUsage.Normal)
            baseName += "_normal";
        else if (usage == TextureUsage.DetailNormal)
            baseName += "_detail";
        string path = UniquePath(texDir, baseName, ".png", cache.Values.Select(t => AssetDatabase.GetAssetPath(t)));

        int width = main.width, height = main.height;
        Texture2D output;
        if (usage == TextureUsage.Mask)
        {
            Color32[] mr = tex != null ? ReadPixels32(tex, width, height) : null;
            Color32[] occ = second != null ? ReadPixels32(second, width, height) : null;
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++)
            {
                // glTF: G roughness, B metallic, occlusion in R of its own texture. B = detail mask, keep at 1.
                byte metal = mr != null ? mr[i].b : (byte)255;
                byte smooth = mr != null ? (byte)(255 - mr[i].g) : (byte)255;
                byte ao = occ != null ? occ[i].r : (byte)255;
                pixels[i] = new Color32(metal, ao, 255, smooth);
            }
            output = NewTexture(width, height, pixels);
        }
        else if (usage == TextureUsage.DetailNormal)
        {
            // HDRP detail map: R albedo (0.5 neutral), G normal y, B smoothness (0.5 neutral), A normal x
            Color32[] normal = ReadPixels32(tex, width, height);
            var pixels = new Color32[normal.Length];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(128, normal[i].g, 128, normal[i].r);
            output = NewTexture(width, height, pixels);
        }
        else
            output = ReadPixels(tex, width, height);

        File.WriteAllBytes(path, output.EncodeToPNG());
        Object.DestroyImmediate(output);

        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = usage == TextureUsage.Normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        importer.sRGBTexture = usage == TextureUsage.Color;
        importer.alphaIsTransparency = false;
        importer.maxTextureSize = Mathf.Max(2048, Mathf.NextPowerOfTwo(Mathf.Max(width, height)));
        importer.SaveAndReimport();

        var result = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        cache[key] = result;
        return result;
    }

    static Texture2D NewTexture(int width, int height, Color32[] pixels)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
        texture.SetPixels32(pixels);
        texture.Apply();
        return texture;
    }

    static Color32[] ReadPixels32(Texture src, int width, int height)
    {
        var texture = ReadPixels(src, width, height);
        var pixels = texture.GetPixels32();
        Object.DestroyImmediate(texture);
        return pixels;
    }

    static Color AverageColor(Texture src, Dictionary<Texture, Color> cache)
    {
        if (cache.TryGetValue(src, out var avg))
            return avg;
        var pixels = ReadPixels32(src, 64, 64); // bilinear downscale is enough for an average
        Vector4 sum = Vector4.zero;
        foreach (var p in pixels)
            sum += new Vector4(p.r, p.g, p.b, p.a);
        sum /= pixels.Length * 255f;
        avg = new Color(sum.x, sum.y, sum.z, sum.w);
        cache[src] = avg;
        return avg;
    }

    static Texture2D ReadPixels(Texture src, int width, int height)
    {
        // keep the source color space so the bytes are copied unchanged
        bool srgb = src.isDataSRGB;
        var rt = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32,
                                            srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
        var previous = RenderTexture.active;
        Graphics.Blit(src, rt);
        RenderTexture.active = rt;
        var result = new Texture2D(width, height, TextureFormat.RGBA32, false, !srgb);
        result.ReadPixels(new Rect(0, 0, width, height), 0, 0);
        result.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);
        return result;
    }

    // ---------------------------------------------------------------- material assignment

    static string CreatePrefab(string gltfPath, ModelInfo info)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(gltfPath);
        if (model == null)
            return null;

        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
        if (instance == null)
            instance = Object.Instantiate(model);
        instance.name = Path.GetFileNameWithoutExtension(gltfPath) + "_HDRP";
        try
        {
            ApplyConvertedMaterials(instance, false, new Dictionary<string, ModelInfo> { { gltfPath, info } });
            string prefabPath = $"{Path.GetDirectoryName(gltfPath).Replace('\\', '/')}/{instance.name}.prefab";
            // an instance of an imported model is saved as a prefab variant: mesh changes in the .glb still come through
            PrefabUtility.SaveAsPrefabAsset(instance, prefabPath);
            return prefabPath;
        }
        finally
        {
            Object.DestroyImmediate(instance);
        }
    }

    /// <summary>Replaces glTF materials on all renderers below 'root' by their converted HDRP Lit version.</summary>
    public static int ApplyConvertedMaterials(GameObject root, bool recordUndo, Dictionary<string, ModelInfo> cache)
    {
        int swapped = 0;
        foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
        {
            var materials = renderer.sharedMaterials;
            Mesh mesh = GetMesh(renderer);
            bool changed = false;
            for (int i = 0; i < materials.Length; i++)
            {
                var src = materials[i];
                if (src == null)
                    continue;
                string gltfPath = AssetDatabase.GetAssetPath(src);
                if (!IsGltf(gltfPath))
                    continue;
                if (!cache.TryGetValue(gltfPath, out var info))
                    cache[gltfPath] = info = ModelInfo.Load(gltfPath);

                Color vertexColor = info.SubmeshColor(mesh, i, src);
                string name = info.VariantName(src, vertexColor);
                var converted = AssetDatabase.LoadAssetAtPath<Material>($"{GetOutputDir(gltfPath)}/Materials/{name}.mat");
                if (converted == null)
                {
                    Debug.LogWarning(LogPrefix + $"No converted material '{name}'. Run '{ConvertMenu}' on {gltfPath} first.");
                    continue;
                }
                materials[i] = converted;
                changed = true;
                swapped++;
            }
            if (!changed)
                continue;
            if (recordUndo)
                Undo.RecordObject(renderer, "Apply converted HDRP Lit materials");
            renderer.sharedMaterials = materials;
            if (recordUndo)
                PrefabUtility.RecordPrefabInstancePropertyModifications(renderer);
        }
        return swapped;
    }

    static Mesh GetMesh(Renderer renderer)
    {
        if (renderer is SkinnedMeshRenderer skinned)
            return skinned.sharedMesh;
        var filter = renderer.GetComponent<MeshFilter>();
        return filter != null ? filter.sharedMesh : null;
    }

    // ---------------------------------------------------------------- model info

    /// <summary>Material names, glTF json and the vertex colors each material is used with.</summary>
    public class ModelInfo
    {
        public Dictionary<Material, string> baseNames = new Dictionary<Material, string>();
        Dictionary<string, JSONNode> jsonByName = new Dictionary<string, JSONNode>();
        Dictionary<Material, SortedDictionary<string, Color>> colorsPerMaterial = new Dictionary<Material, SortedDictionary<string, Color>>();
        Dictionary<string, Color> jsonMeanColor = new Dictionary<string, Color>(); // fallback when a mesh cannot be read
        Dictionary<string, int> unwrapUV = new Dictionary<string, int>();         // per material: UV set within [0, 1], -1 if none
        Dictionary<(Mesh, int), Color> submeshColorCache = new Dictionary<(Mesh, int), Color>();

        public static ModelInfo Load(string gltfPath)
        {
            var info = new ModelInfo();

            // unique, stable output name for every material (sorted by local file id)
            var materials = AssetDatabase.LoadAllAssetsAtPath(gltfPath).OfType<Material>()
                .OrderBy(m => AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out string _, out long id) ? id : 0)
                .ToList();
            var used = new HashSet<string>();
            foreach (var m in materials)
            {
                string baseName = SanitizeName(string.IsNullOrEmpty(m.name) ? "material" : m.name);
                string name = baseName;
                for (int i = 1; !used.Add(name.ToLowerInvariant()); i++)
                    name = $"{baseName}_{i}";
                info.baseNames[m] = name;
            }

            try
            {
                info.ReadGltf(gltfPath);
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogPrefix + $"Could not read the glTF json of {gltfPath}: {e.Message}");
            }

            // vertex colors used with each material in the model
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(gltfPath);
            if (model != null)
            {
                foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    var mesh = GetMesh(renderer);
                    var shared = renderer.sharedMaterials;
                    for (int i = 0; i < shared.Length; i++)
                    {
                        if (shared[i] == null || !info.baseNames.ContainsKey(shared[i]))
                            continue;
                        Color color = info.SubmeshColor(mesh, i, shared[i]);
                        if (!info.colorsPerMaterial.TryGetValue(shared[i], out var set))
                            info.colorsPerMaterial[shared[i]] = set = new SortedDictionary<string, Color>();
                        set[ColorKey(color)] = color;
                    }
                }
            }
            return info;
        }

        public JSONNode GetJson(Material m) => m != null && jsonByName.TryGetValue(m.name, out var json) ? json : null;

        public IEnumerable<(Material, Color)> AllVariants()
        {
            foreach (var m in baseNames.Keys)
            {
                if (colorsPerMaterial.TryGetValue(m, out var colors) && colors.Count > 0)
                    foreach (var c in colors.Values)
                        yield return (m, c);
                else
                    yield return (m, FallbackColor(m)); // material not used by a renderer
            }
        }

        public string VariantName(Material m, Color vertexColor)
        {
            string name = baseNames[m];
            if (colorsPerMaterial.TryGetValue(m, out var colors) && colors.Count > 1)
                name += "_" + ColorKey(vertexColor);
            return name;
        }

        // Average vertex color of a submesh (white when the mesh has none).
        public Color SubmeshColor(Mesh mesh, int submesh, Material material)
        {
            if (mesh == null || submesh >= mesh.subMeshCount)
                return FallbackColor(material);
            if (submeshColorCache.TryGetValue((mesh, submesh), out var cached))
                return cached;

            Color result = FallbackColor(material);
            try
            {
                using (var dataArray = Mesh.AcquireReadOnlyMeshData(mesh))
                {
                    var data = dataArray[0];
                    if (!data.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color))
                        result = Color.white;
                    else
                    {
                        using (var colors = new NativeArray<Color>(data.vertexCount, Allocator.Temp))
                        using (var indices = new NativeArray<int>(data.GetSubMesh(submesh).indexCount, Allocator.Temp))
                        {
                            data.GetColors(colors);
                            data.GetIndices(indices, submesh);
                            Vector4 sum = Vector4.zero, min = Vector4.one * float.MaxValue, max = Vector4.one * float.MinValue;
                            foreach (int index in indices)
                            {
                                Vector4 c = colors[index];
                                sum += c;
                                min = Vector4.Min(min, c);
                                max = Vector4.Max(max, c);
                            }
                            if (indices.Length > 0)
                            {
                                result = sum / indices.Length;
                                if ((max - min).magnitude > 0.1f)
                                    Debug.LogWarning(LogPrefix + $"Vertex colors vary within '{mesh.name}' submesh {submesh} ({material.name}), HDRP Lit uses the average.");
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning(LogPrefix + $"Could not read vertex colors of '{mesh.name}', using the material average: {e.Message}");
            }
            submeshColorCache[(mesh, submesh)] = result;
            return result;
        }

        /// <summary>Lowest UV set (0-3) that all primitives of the material have and whose coordinates lie within [0, 1], -1 if none.</summary>
        public int UnwrapUV(Material m) => m != null && unwrapUV.TryGetValue(m.name, out int uv) ? uv : -1;

        Color FallbackColor(Material m) => m != null && jsonMeanColor.TryGetValue(m.name, out var c) ? c : Color.white;

        static string ColorKey(Color c) => ColorUtility.ToHtmlStringRGBA(c);

        // Reads the json (and for .glb the binary chunk, to compute the mean vertex color per material).
        void ReadGltf(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            string jsonText;
            byte[] bin = null;
            if (bytes.Length >= 12 && BitConverter.ToUInt32(bytes, 0) == 0x46546C67) // "glTF"
            {
                int jsonLength = (int)BitConverter.ToUInt32(bytes, 12);
                jsonText = Encoding.UTF8.GetString(bytes, 20, jsonLength);
                int binStart = 20 + jsonLength;
                if (bytes.Length >= binStart + 8)
                {
                    int binLength = (int)BitConverter.ToUInt32(bytes, binStart);
                    bin = new byte[binLength];
                    Buffer.BlockCopy(bytes, binStart + 8, bin, 0, binLength);
                }
            }
            else
                jsonText = Encoding.UTF8.GetString(bytes);

            JSONNode root = JSON.Parse(jsonText);
            JSONNode materials = root["materials"];
            for (int i = 0; i < materials.Count; i++)
            {
                string name = materials[i]["name"].Value;
                if (!jsonByName.ContainsKey(name))
                    jsonByName[name] = materials[i];
            }

            if (bin == null)
                return;
            var sums = new Dictionary<int, (Vector4 sum, int count)>();
            var inRange = new Dictionary<int, bool[]>(); // per material: UV set n exists on all primitives and lies within [0, 1]
            JSONNode meshes = root["meshes"];
            for (int m = 0; m < meshes.Count; m++)
            {
                JSONNode primitives = meshes[m]["primitives"];
                for (int p = 0; p < primitives.Count; p++)
                {
                    JSONNode prim = primitives[p];
                    if (!prim.HasKey("material"))
                        continue;
                    int material = prim["material"].AsInt;
                    JSONNode attributes = prim["attributes"];

                    if (!inRange.TryGetValue(material, out var ok))
                        inRange[material] = ok = new[] { true, true, true, true };
                    for (int uv = 0; uv < 4; uv++)
                        ok[uv] &= attributes.HasKey("TEXCOORD_" + uv) && UVInRange(root, bin, attributes["TEXCOORD_" + uv].AsInt);

                    if (attributes.HasKey("COLOR_0"))
                    {
                        var (sum, count) = sums.TryGetValue(material, out var s) ? s : (Vector4.zero, 0);
                        sums[material] = AddAccessor(root, bin, attributes["COLOR_0"].AsInt, sum, count);
                    }
                }
            }
            foreach (var pair in sums)
                if (pair.Value.count > 0)
                    jsonMeanColor[materials[pair.Key]["name"].Value] = pair.Value.sum / pair.Value.count;
            foreach (var pair in inRange)
                unwrapUV[materials[pair.Key]["name"].Value] = Array.IndexOf(pair.Value, true);
        }

        // true when all texture coordinates of the accessor lie within [0, 1] (an unwrap, not a tiling layout)
        static bool UVInRange(JSONNode root, byte[] bin, int accessorIndex)
        {
            JSONNode accessor = root["accessors"][accessorIndex];
            if (accessor.HasKey("min") && accessor.HasKey("max"))
                return accessor["min"][0].AsFloat >= -0.01f && accessor["min"][1].AsFloat >= -0.01f
                    && accessor["max"][0].AsFloat <= 1.01f && accessor["max"][1].AsFloat <= 1.01f;
            if (!accessor.HasKey("bufferView"))
                return false;
            JSONNode view = root["bufferViews"][accessor["bufferView"].AsInt];
            int componentType = accessor["componentType"].AsInt;
            if (componentType != 5126)
                return componentType == 5121 || componentType == 5123 ? accessor["normalized"].AsBool : false; // normalized ints are always in [0, 1]
            int stride = view.HasKey("byteStride") ? view["byteStride"].AsInt : 8;
            int offset = ReadInt(view["byteOffset"], 0) + ReadInt(accessor["byteOffset"], 0);
            int n = accessor["count"].AsInt;
            for (int i = 0; i < n; i++)
            {
                float u = BitConverter.ToSingle(bin, offset + i * stride);
                float v = BitConverter.ToSingle(bin, offset + i * stride + 4);
                if (u < -0.01f || u > 1.01f || v < -0.01f || v > 1.01f)
                    return false;
            }
            return true;
        }

        static (Vector4, int) AddAccessor(JSONNode root, byte[] bin, int accessorIndex, Vector4 sum, int count)
        {
            JSONNode accessor = root["accessors"][accessorIndex];
            if (!accessor.HasKey("bufferView"))
                return (sum, count);
            JSONNode view = root["bufferViews"][accessor["bufferView"].AsInt];
            int components = accessor["type"].Value == "VEC4" ? 4 : 3;
            int componentType = accessor["componentType"].AsInt;
            int componentSize = componentType == 5126 ? 4 : componentType == 5123 ? 2 : 1;
            int stride = view.HasKey("byteStride") ? view["byteStride"].AsInt : components * componentSize;
            int offset = ReadInt(view["byteOffset"], 0) + ReadInt(accessor["byteOffset"], 0);
            int n = accessor["count"].AsInt;
            for (int i = 0; i < n; i++)
            {
                var c = new Vector4(0, 0, 0, 1);
                for (int k = 0; k < components; k++)
                {
                    int at = offset + i * stride + k * componentSize;
                    c[k] = componentType == 5126 ? BitConverter.ToSingle(bin, at)
                         : componentType == 5123 ? BitConverter.ToUInt16(bin, at) / 65535f
                         : bin[at] / 255f;
                }
                sum += c;
            }
            return (sum, count + n);
        }
    }

    // ---------------------------------------------------------------- helpers

    static string UniquePath(string dir, string baseName, string ext, IEnumerable<string> taken)
    {
        var takenSet = new HashSet<string>(taken);
        string path = $"{dir}/{baseName}{ext}";
        for (int i = 1; takenSet.Contains(path); i++)
            path = $"{dir}/{baseName}_{i}{ext}";
        return path;
    }

    static string GetOutputDir(string gltfPath) =>
        $"{Path.GetDirectoryName(gltfPath).Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(gltfPath)}_HDRP";

    static bool IsGltf(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".glb" || ext == ".gltf";
    }

    static string SanitizeName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return name.Trim();
    }

    static float ReadFloat(JSONNode node, float fallback) => node != null && node.IsNumber ? node.AsFloat : fallback;
    static int ReadInt(JSONNode node, int fallback) => node != null && node.IsNumber ? node.AsInt : fallback;

    static Color ReadColor(JSONNode node, Color fallback)
    {
        if (node == null || !node.IsArray || node.Count < 3)
            return fallback;
        return new Color(node[0].AsFloat, node[1].AsFloat, node[2].AsFloat, node.Count > 3 ? node[3].AsFloat : 1f);
    }
}
