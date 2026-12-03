using Assets.Scripts.io;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

[RequireComponent(typeof(ConvertToLayeredLit))]
[AddComponentMenu("Cad2Render/MaterialRandomizers/DefectMask To LayerMask")]
public class DefectMaskToLayerMask : MaterialRandomizerInterface
{

    private ComputeShader DefectToLayerMaskShader;
    private bool warnedNotLayered = false;

    public override int getPriority() { return -52; }//run after reduce defects

    // Without a layer mask HDRP shows the top (defect) layer everywhere. Hide it, so the render without defects
    // matches the render with defects outside the defect areas (same as an empty defect map).
    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        Material material = textures.rend.sharedMaterials[textures.materialIndex];
        if (material == null || material.shader.name != "HDRP/LayeredLit")
            return;
        Color mask = Color.white;
        int layerIndex = textures.GetCurrentLinkedInt("_LayerCount") - 1; // same channel choice as DefectToLayerMask.compute
        if (layerIndex == 0) mask.a = 0;
        else if (layerIndex == 1) mask.r = 0;
        else if (layerIndex == 2) mask.g = 0;
        else if (layerIndex == 3) mask.b = 0;
        textures.set(MaterialTextures.MapTypes.layerMask, null, mask);
    }


    public void Awake()
    {
        DefectToLayerMaskShader = MyResourceManager.loadComputeShader("DefectToLayerMask");
    }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        Material material = textures.rend.sharedMaterials[textures.materialIndex];
        if (material == null || material.shader.name != "HDRP/LayeredLit")
        {
            if (!warnedNotLayered)
                Debug.LogWarning($"DefectMaskToLayerMask on '{name}': material '{(material != null ? material.name : "null")}' is not HDRP/LayeredLit, add a ConvertToLayeredLit. Skipping.", this);
            warnedNotLayered = true;
            return;
        }

        int kernelHandle = DefectToLayerMaskShader.FindKernel("CSMain");

        var layerMaskMap = textures.ensureExistence(MaterialTextures.MapTypes.layerMask, Color.white);
        DefectToLayerMaskShader.SetTexture(kernelHandle, "LayerMaskInOut", layerMaskMap);

        var defectMap = textures.ensureExistence(MaterialTextures.MapTypes.defectMap, textures.falseColor != null ? textures.falseColor.falseColor : Color.black);
        DefectToLayerMaskShader.SetTexture(kernelHandle, "DefectMaskIn", defectMap);

        DefectToLayerMaskShader.SetInt("layerCount", textures.GetCurrentLinkedInt("_LayerCount"));

        DefectToLayerMaskShader.Dispatch(kernelHandle, (textures.resolution.x + 7) / 8, (textures.resolution.y + 7) / 8, 1);
    }
}