using System.Collections;
using UnityEngine;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;


[AddComponentMenu("Cad2Render/MaterialRandomizers/Material Model")]
public class MaterialModelRandomizeHandler : MaterialRandomizerInterface
{
    public MaterialModelRandomizeData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    public override int getPriority() { return 100; }
    private Material[] materials = new Material[0];
    public void Awake()
    {
        if (!checkSettings())
            return;
        materials = MyResourceManager.LoadAll<Material>(dataset.materialsPath);
        
        if (materials.Length == 0)
            Debug.LogWarning("No materials found in " + dataset.materialsPath);
    }

    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (materials.Length == 0)
            return;
        var temp = textures.rend.materials;
        temp[textures.materialIndex] = materials[rng.IntRange(0, materials.Length)];
        textures.rend.materials = temp;
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}