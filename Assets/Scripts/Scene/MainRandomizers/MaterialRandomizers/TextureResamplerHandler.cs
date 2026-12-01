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
        texResampler = new TextureResampler(dataset);
    }

    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        bool first = true;
        foreach (MaterialTextures.MapTypes type in dataset.resampleTextures)
        {
            if (first)
                texResampler.ResampleTexture(textures, textures.get(type), type, ref rng);
            else
                texResampler.applyPreviousResample(textures, type);
            first = false;
        }
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}