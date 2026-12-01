using System.Drawing;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using static UnityEditor.ShaderUtil;

[AddComponentMenu("Cad2Render/MaterialRandomizers/Convert to LayeredLit")]
public class ConvertToLayeredLit : MaterialRandomizerInterface
{
    Shader layeredShader;

    [Tooltip("LayeredLit has no clear coat. When the Lit material has a coat (car paint), raise the smoothness towards the " +
             "smoothness of HDRP's coat layer, so the reflections stay sharp.")]
    public bool approximateClearCoat = true;
    const float ClearCoatSmoothness = 0.9f; // CLEAR_COAT_PERCEPTUAL_SMOOTHNESS in HDRP Lit.hlsl

    // Lit properties copied to layer 0 and 1 of the LayeredLit material ("_Metallic" -> "_Metallic0", "_Metallic1")
    static readonly string[] layerFloats = {
        "_Metallic", "_Smoothness", "_NormalScale",
        // with a mask map HDRP uses these ranges instead of _Metallic/_Smoothness
        "_MetallicRemapMin", "_MetallicRemapMax",
        "_SmoothnessRemapMin", "_SmoothnessRemapMax",
        "_AORemapMin", "_AORemapMax",
        "_AlphaRemapMin", "_AlphaRemapMax",
        "_UVBase", "_UVDetail",
        "_DetailAlbedoScale", "_DetailNormalScale", "_DetailSmoothnessScale",
    };
    static readonly string[] layerVectors = { "_UVMappingMask", "_UVDetailsMappingMask", "_DetailMap_ST" };
    // properties that have the same name in Lit and LayeredLit
    static readonly string[] sharedFloats = { "_UVEmissive", "_AlbedoAffectEmissive" };
    static readonly string[] sharedVectors = { "_UVMappingMaskEmissive", "_EmissiveColorMap_ST" };

    public override int getPriority() { return 99; } //right after the materialModelRandomizer
    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        //TODO: fix bug when no texture is assigned on creation to: basecolor, normalMap or maskMap
        Material[] materials = textures.rend.materials;
        Material source = materials[textures.materialIndex];
        if (source.shader.name == "HDRP/LayeredLit")
            return;
        if(layeredShader == null)
            layeredShader = Shader.Find("HDRP/LayeredLit");
        Material layered = new Material(layeredShader);
        layered.name = source.name; // keep the name, material filters of later randomizers match on it
        layered.SetFloat("_DoubleSidedEnable", 1.0f);

        layered.SetColor("_BaseColor0", textures.GetCurrentLinkedColor("_BaseColor"));
        layered.SetColor("_BaseColor1", textures.GetCurrentLinkedColor("_BaseColor"));
        var baseColorMap = textures.GetCurrentLinkedTexture("_BaseColorMap");
        if (baseColorMap != null)
            baseColorMap.wrapMode = TextureWrapMode.Mirror;
        layered.SetTexture("_BaseColorMap0", baseColorMap);
        layered.SetTexture("_BaseColorMap1", baseColorMap);
        layered.SetVector("_BaseColorMap0_ST", textures.GetCurrentLinkedVector("_BaseColorMap_ST"));
        layered.SetVector("_BaseColorMap1_ST", textures.GetCurrentLinkedVector("_BaseColorMap_ST"));

        layered.SetVector("_LayerMaskMap_ST", textures.GetCurrentLinkedVector("_BaseColorMap_ST"));

        var normalMap = textures.GetCurrentLinkedTexture("_NormalMap");
        if (normalMap != null)
            normalMap.wrapMode = TextureWrapMode.Mirror;
        layered.SetTexture("_NormalMap0", normalMap);
        layered.SetTexture("_NormalMap1", normalMap);
        layered.SetTexture("_BentNormalMap0", textures.GetCurrentLinkedTexture("_BentNormalMap"));

        var maskMap = textures.GetCurrentLinkedTexture("_MaskMap");
        if (maskMap != null)
            maskMap.wrapMode = TextureWrapMode.Mirror;
        layered.SetTexture("_MaskMap0", maskMap);
        layered.SetTexture("_MaskMap1", maskMap);

        // metallic, smoothness, remap ranges, UV sets and detail settings for both layers
        foreach (string property in layerFloats)
            if (source.HasFloat(property))
            {
                float value = textures.GetCurrentLinkedFloat(property);
                layered.SetFloat(property + "0", value);
                layered.SetFloat(property + "1", value);
            }
        layered.SetFloat("_NormalScale1", 1);//make sure normal map changes are always fully visible when generating defects.
        foreach (string property in layerVectors)
            if (source.HasVector(property))
            {
                // "_DetailMap_ST" -> "_DetailMap0_ST"
                Vector4 value = textures.GetCurrentLinkedVector(property);
                layered.SetVector(LayerName(property, 0), value);
                layered.SetVector(LayerName(property, 1), value);
            }
        // the layer mask (defects) uses the same UV set as the base maps, like the false color annotation
        if (source.HasFloat("_UVBase"))
        {
            layered.SetFloat("_UVBlendMask", textures.GetCurrentLinkedFloat("_UVBase"));
            if (source.HasVector("_UVMappingMask"))
                layered.SetVector("_UVMappingMaskBlendMask", textures.GetCurrentLinkedVector("_UVMappingMask"));
        }
        if (approximateClearCoat && source.HasFloat("_CoatMask") && source.IsKeywordEnabled("_MATERIAL_FEATURE_CLEAR_COAT"))
        {
            float coat = Mathf.Clamp01(textures.GetCurrentLinkedFloat("_CoatMask"));
            foreach (string property in new[] { "_Smoothness", "_SmoothnessRemapMin", "_SmoothnessRemapMax" })
                for (int layer = 0; layer < 2; layer++)
                {
                    float value = layered.GetFloat(property + layer);
                    layered.SetFloat(property + layer, Mathf.Max(value, Mathf.Lerp(value, ClearCoatSmoothness, coat)));
                }
        }
        if (source.HasTexture("_DetailMap"))
        {
            var detailMap = textures.GetCurrentLinkedTexture("_DetailMap");
            layered.SetTexture("_DetailMap0", detailMap);
            layered.SetTexture("_DetailMap1", detailMap);
        }

        // emission
        if (source.HasColor("_EmissiveColor"))
        {
            layered.SetFloat("_UseEmissiveIntensity", 0.0f); // _EmissiveColor already contains the intensity
            layered.SetColor("_EmissiveColor", textures.GetCurrentLinkedColor("_EmissiveColor"));
            layered.SetTexture("_EmissiveColorMap", textures.GetCurrentLinkedTexture("_EmissiveColorMap"));
            foreach (string property in sharedFloats)
                if (source.HasFloat(property))
                    layered.SetFloat(property, textures.GetCurrentLinkedFloat(property));
            foreach (string property in sharedVectors)
                if (source.HasVector(property))
                    layered.SetVector(property, textures.GetCurrentLinkedVector(property));
        }

        //make sure material randomizers that use [_BaseColor, _Smoothness, _Metallic] work with the layerelit shader
        textures.newProperties.SetColor("_BaseColor", textures.GetCurrentLinkedColor("_BaseColor"));
        textures.newProperties.SetFloat("_Smoothness", textures.GetCurrentLinkedFloat("_Smoothness"));
        textures.newProperties.SetFloat("_Metallic", textures.GetCurrentLinkedFloat("_Metallic"));

        // Add Layer 1
        layered.SetInt("_LayerCount", 2);
        HDMaterial.ValidateMaterial(layered);
        // replace only this material slot, renderers can have several materials
        materials[textures.materialIndex] = layered;
        textures.rend.materials = materials;


    }

    // "_UVMappingMask" -> "_UVMappingMask0", "_DetailMap_ST" -> "_DetailMap0_ST"
    static string LayerName(string property, int layer)
    {
        return property.EndsWith("_ST")
            ? property.Substring(0, property.Length - 3) + layer + "_ST"
            : property + layer;
    }
}
