using System.Collections;
using UnityEngine;


[AddComponentMenu("Cad2Render/MaterialRandomizers/Texture Resampler")]
public class TextureResamplerHandler : MaterialRandomizerInterface
{
    //private RandomNumberGenerator rng;
    private TextureResampler texResampler;
    public TextureResamplerData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    public void Awake()
    {
        if (!checkSettings())
            return;
        texResampler = new TextureResampler(dataset);
    }

    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        bool located = false; // sample locations made, by the first map that exists
        foreach (MaterialTextures.MapTypes type in dataset.resampleTextures)
        {
            Texture source = textures.GetCurrentLinkedTexture(type);
            if (source == null)
                continue; // the material has no such map: nothing to resample

            // a map made by an earlier randomizer is the texture that is written: read from a copy
            RenderTexture copy = null;
            if (source == textures.get(type))
            {
                copy = RenderTexture.GetTemporary(((RenderTexture)source).descriptor);
                copy.wrapMode = source.wrapMode;
                Graphics.CopyTexture(source, copy);
                source = copy;
            }

            if (located)
                texResampler.applyPreviousResample(textures, source, type);
            else
                located = texResampler.ResampleTexture(textures, source, type, ref rng);

            if (copy != null)
                RenderTexture.ReleaseTemporary(copy);
        }
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}