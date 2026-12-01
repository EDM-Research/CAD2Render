using System;
using UnityEngine;
using UnityEngine.Rendering;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;

/// <summary>
/// Orange peel paint defect: zones of fine bumps in the paint. Low frequency noise decides where (and how strong),
/// high frequency noise gives the bumps, written to the normal map. The zones are annotated in the defect map.
/// </summary>
[AddComponentMenu("Cad2Render/MaterialRandomizers/Orange peel generation")]
public class OrangePeelGenerationHandler : MaterialRandomizerInterface
{
    public OrangePeelGenerationData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    private ComputeShader orangePeelShader;
    private LocalKeyword changeNormalMap;
    private LocalKeyword changeMaskMap;
    private bool warnedFrequency = false;

    public void Awake()
    {
        orangePeelShader = MyResourceManager.loadComputeShader("OrangePeelGenerator");
        changeNormalMap = new LocalKeyword(orangePeelShader, "changeNormalMap");
        changeMaskMap = new LocalKeyword(orangePeelShader, "changeMaskMap");
    }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        int kernelHandle = orangePeelShader.FindKernel("CSMain");

        if (dataset.changeNormalMap)
        {
            orangePeelShader.EnableKeyword(changeNormalMap);
            // flat normal in the packed format: HDRP reads x = r * a, the compute shaders read x = a
            var normalMap = textures.ensureExistence(MaterialTextures.MapTypes.normalMap, new Color(1.0f, 0.5f, 0.0f, 0.5f));
            orangePeelShader.SetTexture(kernelHandle, "NormalMapInOut", normalMap);
        }
        else
            orangePeelShader.DisableKeyword(changeNormalMap);

        if (dataset.changeMaskMap)
        {
            orangePeelShader.EnableKeyword(changeMaskMap);
            // R metallic, G occlusion, B detail mask (1 keeps an existing detail map visible), A smoothness
            var maskMap = textures.ensureExistence(MaterialTextures.MapTypes.maskMap, new Color(textures.GetCurrentLinkedFloat("_Metallic"), 1, 1,
                                                                                                textures.GetCurrentLinkedFloat("_Smoothness")));
            orangePeelShader.SetTexture(kernelHandle, "MaskMapInOut", maskMap);
            orangePeelShader.SetFloat("smoothnessReduction", dataset.smoothnessReduction);
        }
        else
            orangePeelShader.DisableKeyword(changeMaskMap);

        var defectMap = textures.ensureExistence(MaterialTextures.MapTypes.defectMap, textures.falseColor != null ? textures.falseColor.falseColor : Color.black);
        orangePeelShader.SetTexture(kernelHandle, "DefectMapInOut", defectMap);

        int resolution = Math.Max(1, textures.resolution.x);
        if (!warnedFrequency && dataset.peelFrequency > resolution / 4.0f)
        {
            Debug.LogWarning($"Orange peel: peelFrequency {dataset.peelFrequency} is too high for a {resolution} texture, bumps smaller than 4 texels alias. Use <= {resolution / 4} or a higher generated texture resolution.", this);
            warnedFrequency = true;
        }

        orangePeelShader.SetInt("randSeed", rng.IntRange(128, Int32.MaxValue));
        orangePeelShader.SetInt("zoneOctaves", Mathf.Clamp(dataset.zoneOctaves, 1, 8));
        orangePeelShader.SetInt("peelOctaves", Mathf.Clamp(dataset.peelOctaves, 1, 4));
        orangePeelShader.SetFloat("zoneZoom", dataset.zoneScale / resolution);
        orangePeelShader.SetFloat("peelZoom", dataset.peelFrequency / resolution);
        orangePeelShader.SetFloat("zoneCutoff", rng.Range(dataset.zoneCutoff.x, dataset.zoneCutoff.y));
        orangePeelShader.SetFloat("zoneSoftness", Mathf.Max(0.001f, dataset.zoneSoftness));
        orangePeelShader.SetFloat("peelStrength", rng.Range(dataset.peelStrength.x, dataset.peelStrength.y));
        orangePeelShader.SetFloat("basePeelStrength", Mathf.Clamp01(dataset.basePeelStrength));
        orangePeelShader.SetFloat("defectCutoff", dataset.defectCutoff);
        orangePeelShader.SetFloat("defectTypeAlpha", FalseColor.DefectAlpha(FalseColor.RegisterDefectType(dataset.name)));

        orangePeelShader.Dispatch(kernelHandle, (textures.resolution.x + 7) / 8, (textures.resolution.y + 7) / 8, 1);
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
