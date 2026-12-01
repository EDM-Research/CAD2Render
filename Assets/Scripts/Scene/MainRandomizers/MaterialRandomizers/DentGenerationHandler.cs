using System;
using System.Collections;
using UnityEngine;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;


[AddComponentMenu("Cad2Render/MaterialRandomizers/Dent generation")]
public class DentGenerationHandler : MaterialRandomizerInterface
{
    public DentGenerationData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    //private RenderTexture RustZoneTexture;
    private ComputeShader DentedNormalGenerator;


    public void Awake()
    {
        DentedNormalGenerator = MyResourceManager.loadComputeShader("DentedNormalGenerator");
    }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (!textures.rend.material.IsKeywordEnabled("_NORMALMAP"))
            textures.rend.material.EnableKeyword("_NORMALMAP");
        int kernelHandle = DentedNormalGenerator.FindKernel("CSMain");
        DentedNormalGenerator.SetInt("randSeed", rng.IntRange(128, Int32.MaxValue));

        var normalMap = textures.ensureExistence(MaterialTextures.MapTypes.normalMap, new Color((float)Math.Sqrt(0.5), 0.5f, (float)Math.Sqrt(0.5), 0.5f));
        DentedNormalGenerator.SetTexture(kernelHandle, "NormalMapInOut", normalMap);

        var colorMap = textures.ensureExistence(MaterialTextures.MapTypes.colorMap, textures.GetCurrentLinkedColor("_Color"));
        DentedNormalGenerator.SetTexture(kernelHandle, "ColorMapInOut", colorMap);

        DentedNormalGenerator.SetInt("useNormalMapInput", 1);
        DentedNormalGenerator.SetFloat("dentStrength", dataset.dentStrength);
        DentedNormalGenerator.SetFloat("dentSize", dataset.dentSize);

        //execute shader
        DentedNormalGenerator.Dispatch(kernelHandle, textures.resolution.x / 8, textures.resolution.y / 8, 1);

        textures.get(MaterialTextures.MapTypes.colorMap).wrapMode = TextureWrapMode.Repeat;
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}