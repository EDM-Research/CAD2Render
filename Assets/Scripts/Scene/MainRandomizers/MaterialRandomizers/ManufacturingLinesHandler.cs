using System;
using System.Collections;
using UnityEngine;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;


[AddComponentMenu("Cad2Render/MaterialRandomizers/ManufacturingLines")]
public class ManufacturingLinesHandler : MaterialRandomizerInterface
{
    //private RandomNumberGenerator rng;
    private ComputeShader LineTextureGenerationShader;
    private RenderTexture LineZoneTexture;
    public ManufacturingLinesData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    public void Awake()
    {
        LineTextureGenerationShader = MyResourceManager.loadComputeShader("LineTextureGenerator");
    }

    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        var ColorTexture = textures.ensureExistence(MaterialTextures.MapTypes.colorMap, Color.white); // HDRP multiplies it with _BaseColor
        int texSizeX = ColorTexture.width;
        int texSizeY = ColorTexture.height;
        updateLineZoneTexture(texSizeX, texSizeY);


        int kernelHandle = LineTextureGenerationShader.FindKernel("CSMain");
        LineTextureGenerationShader.SetInt("randSeed", rng.IntRange(128, Int32.MaxValue));
        LineTextureGenerationShader.SetFloat("lineSpacing", dataset.lineSpacing);
        LineTextureGenerationShader.SetTexture(kernelHandle, "Result", ColorTexture);
        LineTextureGenerationShader.SetTexture(kernelHandle, "parameterTexture", LineZoneTexture);

        LineTextureGenerationShader.Dispatch(kernelHandle, (texSizeX + 7) / 8, (texSizeY + 7) / 8, 1);
    }

    private void updateLineZoneTexture(int resolutionX, int resolutionY)
    {

        if (LineZoneTexture == null || LineZoneTexture.width != resolutionX || LineZoneTexture.height != resolutionY)
        {
            if (LineZoneTexture != null)
                LineZoneTexture.Release();
            LineZoneTexture = new RenderTexture(resolutionX, resolutionY, 0);
            LineZoneTexture.Create();

            if (dataset.LineCreationZoneTexture == null)
            {
                //if no LineAndRustMask was provided create a default mask (no lines, rust everywhere)
                RenderTexture rt = RenderTexture.active;
                RenderTexture.active = LineZoneTexture;
                GL.Clear(true, true, new Color(1, 1, 0)); //red = line creation zones, green = color variation, blue = not used
                RenderTexture.active = rt;
            }
            else
                Graphics.Blit(dataset.LineCreationZoneTexture, LineZoneTexture);
        }
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}