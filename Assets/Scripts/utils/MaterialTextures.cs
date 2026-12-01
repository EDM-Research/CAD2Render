using System;
using System.Collections;
using System.Collections.Generic;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

public class MaterialTextures
{
    private Dictionary<MapTypes, RenderTexture> textures = new Dictionary<MapTypes, RenderTexture>();
    private Dictionary<MapTypes, bool> textureDisabled = new Dictionary<MapTypes, bool>();
    private static RenderTexture resampleLocations;
    public Renderer rend { get; private set; }
    public int materialIndex { get; private set; }
    // the material (instance) of this slot, use this instead of rend.material: that is always the one of slot 0
    public Material material { get => rend.materials[materialIndex]; }
    public FalseColor falseColor { get; set; }
    public bool isActive { get; set; }

    public MaterialPropertyBlock newProperties { get; private set; } = new MaterialPropertyBlock();

    public Vector2Int _resolution;
    public Vector2Int resolution { get => _resolution;}

    ~MaterialTextures()
    {
        foreach (var texture in textures)
            texture.Value.Release();
        if (resampleLocations != null)
            resampleLocations.Release();
        resampleLocations = null;
    }

    public MaterialTextures(Vector2Int resolution, Renderer rend, int materialIndex)
    {
        _resolution = new Vector2Int();
        _resolution.x = Math.Max(0, resolution.x);
        _resolution.y = Math.Max(0, resolution.y);
        UpdateLinkedRenderer(rend, materialIndex);
        isActive = true; // a new entry is created for a renderer of the current randomization
    }
    public void UpdateLinkedRenderer(Renderer rend, int materialIndex)
    {
        foreach (var keyValue in this.textures)
        {
            if (keyValue.Value == null)
                continue;
            if (!textureDisabled.ContainsKey(keyValue.Key))
                textureDisabled.Add(keyValue.Key, true);
        }

        this.rend = rend;
        this.materialIndex = materialIndex;
        this.falseColor = null;

        rend.GetPropertyBlock(newProperties, materialIndex);
        newProperties.Clear();
    }

    public enum MapTypes
    {
        colorMap,
        maskMap,
        detailMap,
        normalMap,
        defectMap,
        layerMask,
    }

    public RenderTexture ensureExistence(MapTypes type, Color backupColor)
    {
        return this.set(type, this.GetCurrentLinkedTexture(type), backupColor);
    }

    // flat normal in the packed format: HDRP reads x = r * a, the compute shaders read x = a
    private static readonly Color flatNormal = new Color(1.0f, 0.5f, 0.0f, 0.5f);

    // The normal map to change: a copy of the current one, flat when the material has none
    public RenderTexture ensureNormalMap()
    {
        return ensureExistence(MapTypes.normalMap, flatNormal);
    }

    // The mask map to change: a copy of the current one. When the material has none, one that looks the same
    // (R metallic, G occlusion, B detail mask, A smoothness; HDRP remaps the values, so the remap ranges are reset)
    public RenderTexture ensureMaskMap()
    {
        bool filled = GetCurrentLinkedTexture(MapTypes.maskMap) == null;
        string layer = topLayerSuffix();
        float metallic = filled ? GetCurrentLinkedFloat("_Metallic" + layer) : 0.0f;
        float smoothness = filled ? GetCurrentLinkedFloat("_Smoothness" + layer) : 0.0f;
        RenderTexture maskMap = ensureExistence(MapTypes.maskMap, new Color(metallic, 1.0f, 1.0f, smoothness));
        if (filled)
            foreach (string range in new[] { "_MetallicRemap", "_SmoothnessRemap", "_AORemap" })
            {
                newProperties.SetFloat(range + "Min" + layer, 0.0f);
                newProperties.SetFloat(range + "Max" + layer, 1.0f);
            }
        return maskMap;
    }

    // suffix of the properties of the layer that gets the generated textures (LayeredLit), empty for other shaders
    private string topLayerSuffix()
    {
        return material.shader.name == "HDRP/LayeredLit" ? (GetCurrentLinkedInt("_LayerCount") - 1).ToString() : "";
    }

    // HDRP only uses a normal or mask map when its keyword is on, and only sets the keywords for textures of the material
    // itself, not for those in the property block. Switch them off again when there is no map at all: a mask map keyword
    // without a map makes the material fully metallic.
    private void updateKeywords()
    {
        Material mat = material;
        if (mat.shader.name != "HDRP/Lit" && mat.shader.name != "HDRP/LayeredLit")
            return;
        string layer = topLayerSuffix();
        CoreUtils.SetKeyword(mat, "_NORMALMAP" + layer, get(MapTypes.normalMap) != null
            || mat.GetTexture("_NormalMap" + layer) != null || mat.GetTexture("_NormalMapOS" + layer) != null || mat.GetTexture("_DetailMap" + layer) != null);
        CoreUtils.SetKeyword(mat, "_MASKMAP" + layer, get(MapTypes.maskMap) != null || mat.GetTexture("_MaskMap" + layer) != null);
    }

    public RenderTexture set(MapTypes type, Texture baseTexture, Color backupColor)
    {
        if (!textures.ContainsKey(type))
            textures.Add(type, null);
        if (textureDisabled.ContainsKey(type))
            textureDisabled.Remove(type);

        RenderTexture newTexture = textures[type];
        setTexture(baseTexture, backupColor, ref newTexture);
        textures[type] = newTexture;
        return newTexture;
    }
    public RenderTexture get(MapTypes type)
    {
        if (textures.ContainsKey(type) && !textureDisabled.ContainsKey(type))
        {
            if (!textures[type].IsCreated())
                textures[type].Create();
            return textures[type];
        }
        else
            return null;
    }

    [Obsolete("Textures are now reused instead of released, use UpdateLinkedRenderer instead.")]
    internal void releaseTextures()
    {
        textureDisabled.Clear();
        foreach (var texture in textures)
            texture.Value.Release();
        if (resampleLocations != null)
            resampleLocations.Release();
        resampleLocations = null;
    }

    public RenderTexture getResamplelocations()
    {
        //return get(MapTypes.resampleLocationMap);
        if (resampleLocations == null || resampleLocations.width != this.resolution.x || resampleLocations.height != this.resolution.y)
        {
            if (resampleLocations != null)
                resampleLocations.Release();
            // float: 8 bit only holds 256 positions per axis
            resampleLocations = new RenderTexture(resolution.x, resolution.y, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            resampleLocations.enableRandomWrite = true;
            resampleLocations.wrapMode = TextureWrapMode.Mirror;
            resampleLocations.Create();
        }
        return resampleLocations;
    }
    
    public string getTextureName(MapTypes type, bool bottomLayer = true)
    {
        if (material.shader.name != "HDRP/LayeredLit")
            switch (type)
            {
                case MapTypes.colorMap:
                    return "_BaseColorMap";
                case MapTypes.maskMap:
                    return "_MaskMap";
                case MapTypes.detailMap:
                    return "_DetailMap";
                case MapTypes.normalMap:
                    return "_NormalMap";
                case MapTypes.defectMap:
                    return "_FalseColorTex";
                case MapTypes.layerMask:
                    return "_LayerMaskMap";
                default:
                    return "";
            }

        int layerIndex = this.GetCurrentLinkedInt("_LayerCount") - 1;
        if (bottomLayer)
            layerIndex = 0;

        switch (type)
        {
            case MapTypes.colorMap:
                return "_BaseColorMap" + layerIndex;
            case MapTypes.maskMap:
                return "_MaskMap" + layerIndex;
            case MapTypes.detailMap:
                return "_DetailMap" + layerIndex;
            case MapTypes.normalMap:
                return "_NormalMap" + layerIndex;
            case MapTypes.defectMap:
                return "_FalseColorTex";
            case MapTypes.layerMask:
                return "_LayerMaskMap";
            default:
                return "";
        }
    }

    public void linkpropertyBlock()
    {
        //texture assignment
        foreach (var keyValue in this.textures)
        {
            if (keyValue.Value == null || textureDisabled.ContainsKey(keyValue.Key))
                continue;
            string textureName = getTextureName(keyValue.Key, false);
            newProperties.SetTexture(textureName, keyValue.Value);
        }
        updateKeywords();

        if (falseColor != null)
        {
            falseColor.falseColorTex = get(MapTypes.defectMap);
            Vector4 scaleOffsetVector;
            // the defect map follows the mapping of the layer mask (LayeredLit) or the base map (Lit)
            Material material = rend.sharedMaterials[materialIndex];
            string uvProperty;
            if (material.shader.name == "HDRP/LayeredLit")
            {
                scaleOffsetVector = GetCurrentLinkedVector($"_BaseColorMap{this.GetCurrentLinkedInt("_LayerCount") - 1}_ST");
                uvProperty = "_UVBlendMask";
            }
            else
            {
                scaleOffsetVector = GetCurrentLinkedVector("_BaseColorMap_ST");
                uvProperty = "_UVBase";
            }
            if (scaleOffsetVector == new Vector4(0, 0, 0, 0))
                scaleOffsetVector = new Vector4(1, 1, 0, 0);
            falseColor.scaleOffset = scaleOffsetVector;
            int uvSet = material.HasFloat(uvProperty) ? Mathf.RoundToInt(material.GetFloat(uvProperty)) : 0;
            falseColor.uvSet = uvSet >= 0 && uvSet <= 3 ? uvSet : 0; // planar/triplanar are not supported
            falseColor.ApplyFalseColorProperties(newProperties);
        }

        rend.SetPropertyBlock(newProperties, materialIndex);
    }

    private void setTexture(Texture source, Color backupColor, ref RenderTexture destination)
    {
        if (destination == null)
        {
            if (resolution.x == 0)
                _resolution.x = (source != null ? source.width : 2048);
            if (resolution.y == 0)
                _resolution.y = (source != null ? source.height : 2048);

            // linear for every map: compute shaders read and write the stored bytes, in a sRGB texture those are not the values
            // that are sampled (0.5 is stored as 0.737)
            destination = new RenderTexture(resolution.x, resolution.y, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            destination.enableRandomWrite = true;
            destination.wrapMode = TextureWrapMode.Mirror;
            destination.autoGenerateMips = true;
            destination.Create();
        }

        if (source == destination)
            return; // already holds this texture (e.g. ensureExistence on a map an earlier randomizer created), a blit onto itself is undefined
        if (source != null)
        {
            //Graphics.Blit(source, destination, new Vector2(((float)resolutionX) / source.width, ((float)resolutionY) / source.height), new Vector2(0, 0)); scale works difrent then expected.  source is automaticly scaled to output texture, and then the scale is applied
            Graphics.Blit(source, destination);
        }
        else
        {
            if (backupColor == null)
                backupColor = new Color(0, 0, 0);
            RenderTexture rt = RenderTexture.active;
            RenderTexture.active = destination;
            GL.Clear(true, true, backupColor);
            RenderTexture.active = rt;
        }
    }

    public Vector4 GetCurrentLinkedVector(string propertyName)
    {
        if (newProperties.HasVector(propertyName))
            return newProperties.GetVector(propertyName);

        else if (rend.materials[materialIndex].HasVector(propertyName))
            return rend.materials[materialIndex].GetVector(propertyName);

        Debug.LogWarning("Error occured while requesting a property of a material. Probably an unsuported material shader is used. <br>Shader: <b>" + material.shader.name + "</b> has no attribute: <b>" + propertyName + "</b>");
        return new Vector4(0, 0, 0, 0);

    }
    public Color GetCurrentLinkedColor(string propertyName)
    {
        if (newProperties.HasColor(propertyName))
            return newProperties.GetColor(propertyName);

        else if (rend.materials[materialIndex].HasColor(propertyName))
            return rend.materials[materialIndex].GetColor(propertyName);

        Debug.LogWarning("Error occured while requesting a property of a material. Probably an unsuported material shader is used. <br>Shader: <b>" + material.shader.name + "</b> has no attribute: <b>" + propertyName + "</b>");
        return new Color(0, 0, 0, 0);
    }

    public Texture GetCurrentLinkedTexture(MapTypes map)
    {
        if(get(map) != null)
            return get(map);
        return GetCurrentLinkedTexture(getTextureName(map), map == MapTypes.defectMap);
    }
    public Texture GetCurrentLinkedTexture(string propertyName, bool suppressWarning = false)
    {
        if (newProperties.HasTexture(propertyName))
            return newProperties.GetTexture(propertyName);

        else if (rend.materials[materialIndex].HasTexture(propertyName))
            return rend.materials[materialIndex].GetTexture(propertyName);
        if(!suppressWarning)
            Debug.LogWarning("Error occured while requesting a property of a material. Probably an unsuported material shader is used. <br>Shader: <b>" + material.shader.name + "</b> has no attribute: <b>" + propertyName + "</b>");
        return null;
        
    }

    public float GetCurrentLinkedFloat(string propertyName)
    {
        if (newProperties.HasFloat(propertyName))
            return newProperties.GetFloat(propertyName);

        else if (rend.materials[materialIndex].HasFloat(propertyName))
            return rend.materials[materialIndex].GetFloat(propertyName);

        Debug.LogWarning("Error occured while requesting a property of a material. Probably an unsuported material shader is used. <br>Shader: <b>" + material.shader.name + "</b> has no attribute: <b>" + propertyName + "</b>");
        return 0.0f;
        
    }

    public int GetCurrentLinkedInt(string propertyName)
    {
        if (newProperties.HasInt(propertyName))
            return newProperties.GetInt(propertyName);

        else if (rend.materials[materialIndex].HasInt(propertyName))
            return rend.materials[materialIndex].GetInt(propertyName);

        Debug.LogWarning("Error occured while requesting a property of a material. Probably an unsuported material shader is used. <br>Shader: <b>" + material.shader.name + "</b> has no attribute: <b>" + propertyName + "</b>");
        return 0;

    }
}
