using System;
using System.Collections;
using UnityEngine;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;


[RequireComponent(typeof(DefectTextureCCLHandler))]
[AddComponentMenu("Cad2Render/MaterialRandomizers/ReduceDefects")]
public class ReduceDefectHandler : MaterialRandomizerInterface
{
    //private RandomNumberGenerator rng;
    private ComputeShader ReduceDefectShader;
    public float reduceRation = 0.2f;
    public override int getPriority() { return -51; }//run after CCL


    public void Awake()
    {
        ReduceDefectShader = MyResourceManager.loadComputeShader("ReduceDefectShader");
    }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (textures.material.shader.name != "HDRP/LayeredLit")
        {
            Debug.LogWarning("ReduceDefectHandler: only works with Layered Lit material.\nReduceDefectHandler is skipped.");
            return;
        }

        var ccl = GetComponent<DefectTextureCCLHandler>();
        if (ccl == null || ccl.labelledTextures != textures || ccl.regionLabels == null)
            return; // no defects labelled for this material

        int kernelHandle = ReduceDefectShader.FindKernel("CSMain");

        //var layerMaskMap = textures.ensureExistence(MaterialTextures.MapTypes.layerMask, Color.white);
        //ReduceDefectShader.SetTexture(kernelHandle, "LayerMaskInOut", layerMaskMap);
        //ReduceDefectShader.SetInt("layerCount", textures.GetCurrentLinkedInt("_LayerCount"));

        var defectMap = textures.ensureExistence(MaterialTextures.MapTypes.defectMap, textures.falseColor != null ? textures.falseColor.falseColor : Color.black);
        ReduceDefectShader.SetTexture(kernelHandle, "DefectMapInOut", defectMap);

        ReduceDefectShader.SetTexture(kernelHandle, "RegionLabels", ccl.regionLabels);
        ReduceDefectShader.SetFloat("reduceRatio", reduceRation);
        ReduceDefectShader.SetInt("randSeed", rng.IntRange(128, Int32.MaxValue));

        ReduceDefectShader.Dispatch(kernelHandle, (textures.resolution.x + 7) / 8, (textures.resolution.y + 7) / 8, 1);
    }
}