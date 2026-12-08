using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;


[AddComponentMenu("Cad2Render/MaterialRandomizers/Main Material Randomizer", 1)]
public class MaterialRandomizeHandler : RandomizerInterface
{
    private List<MaterialTextures> materialTextureTable = new List<MaterialTextures>();
    private List<GameObject> subjectInstances;
    public MaterialRandomizeData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private MaterialRandomizerInterface[] linkedMaterialRandomizers;

    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }
    public void Awake()
    {
        if (!checkSettings())
            return;
        randomizerType = MainRandomizerData.RandomizerTypes.Material;
        LinkGui();
        linkedMaterialRandomizers = GetComponentsInChildren<MaterialRandomizerInterface>();
    }

    // under its button in the GUI: only new materials, only defects, or only the instance step
    protected override (string text, string tooltip, MainRandomizerData.RandomizerTypes phase)[] guiPhaseButtons()
    {
        return new[]
        {
            ("Instance", "The instance step (Object phase).", MainRandomizerData.RandomizerTypes.Object),
            ("Base", "New materials (MaterialBase).", MainRandomizerData.RandomizerTypes.MaterialBase),
            ("Defect", "Defects on the current materials, on top of defects that are already there (MaterialDefect).", MainRandomizerData.RandomizerTypes.MaterialDefect),
        };
    }

    public void initialize(ref List<GameObject> instantiatedModels)
    {
        if(instantiatedModels != null)
            subjectInstances = instantiatedModels;
        else
        {
            subjectInstances = new List<GameObject>();
            subjectInstances.Add(this.gameObject);
        }
    }

    // Override to skip the randomizers of this handler for some materials of the spawned instances
    protected virtual bool useLinkedRandomizers(Renderer rend, int materialIndex) { return true; }
    public MaterialTextures getTextures(int index)
    {
        if (index < materialTextureTable.Count && materialTextureTable[index].isActive)
            return materialTextureTable[index];
        else
            return null;
    }

    // No randomized materials this image (e.g. objects respawned with their prefab materials): getTextures returns nothing
    public void clearActiveTextures()
    {
        foreach (MaterialTextures currentTexture in materialTextureTable)
            currentTexture.isActive = false;
    }

    public void randomizeObjectPass(ref RandomNumberGenerator rng)
    {
        foreach (GameObject instance in subjectInstances)
        {
            MaterialRandomizerInterface[] combinedMaterialRandomizers;

            //Combine material randomizers linked to the instance and the randomizer (unless ransomizer and instance are the same)
            if (instance != this.gameObject)
                combinedMaterialRandomizers = linkedMaterialRandomizers.Concat(instance.GetComponentsInChildren<MaterialRandomizerInterface>()).ToArray();
            else
                combinedMaterialRandomizers = linkedMaterialRandomizers;

            foreach (MaterialRandomizerInterface randomizer in combinedMaterialRandomizers.OrderByDescending(o => o.getPriority()))
            {
                if (randomizer.isActiveAndEnabled && randomizer.checkSettings())
                {
                    if (randomizer.gameObject == this.gameObject)
                        randomizer.RandomizeSingleInstance(instance, ref rng);
                    else
                        randomizer.RandomizeSingleInstance(randomizer.gameObject, ref rng);
                }
            }
        }
    }
    // updateType: MaterialBase (new materials) or MaterialDefect (defects on the current materials)
    private void randomizeMaterialPass(ref RandomNumberGenerator rng, MainRandomizerData.RandomizerTypes updateType)
    {
        bool defects = updateType == MainRandomizerData.RandomizerTypes.MaterialDefect;
        if (!defects)
            clearActiveTextures();

        // defect step: the entries of the last base step, found by renderer and slot (not by position: a renderer that is
        // switched on or off in between would shift every later slot)
        var baseEntries = new Dictionary<(Renderer, int), MaterialTextures>();
        if (defects)
            foreach (MaterialTextures entry in materialTextureTable)
                if (entry.isActive)
                    baseEntries[(entry.rend, entry.materialIndex)] = entry;

        int index = 0;
        foreach (GameObject instance in subjectInstances)
        {
            MaterialRandomizerInterface[] combinedMaterialRandomizers;

            //Combine material randomizers linked to the instance and the randomizer (unless ransomizer and instance are the same)
            if (instance != this.gameObject)
                combinedMaterialRandomizers = linkedMaterialRandomizers.Concat(instance.GetComponentsInChildren<MaterialRandomizerInterface>()).ToArray();
            else
                combinedMaterialRandomizers = linkedMaterialRandomizers;

            foreach (Renderer rend in instance.GetComponentsInChildren<Renderer>())
            {
                for (int materialIndex = 0; materialIndex < rend.materials.Length; ++materialIndex)
                {
                    MaterialTextures textures;
                    if (defects)
                    {
                        //continue on the textures of the last material part, do not reset them. Only materials of the
                        //current objects are active (respawned objects without new materials are not), the others get no defects
                        if (!baseEntries.TryGetValue((rend, materialIndex), out textures))
                            continue;
                    }
                    //Reuse the MaterialTextures objects to limit the amount of textures that need to be created and destroyed
                    else
                    {
                        if (index < materialTextureTable.Count)
                        {
                            materialTextureTable[index].UpdateLinkedRenderer(rend, materialIndex);
                            materialTextureTable[index].isActive = true;
                        }
                        else
                            materialTextureTable.Add(new MaterialTextures(dataset.generatedTextureResolution, rend, materialIndex));
                        textures = materialTextureTable[index];
                        ++index;
                    }

                    //Combine material randomizers linked to the instance and the randomizer (unless ransomizer and instance are the same)
                    if (instance != this.gameObject)
                        combinedMaterialRandomizers = (useLinkedRandomizers(rend, materialIndex) ? linkedMaterialRandomizers : new MaterialRandomizerInterface[0]).Concat(rend.gameObject.GetComponentsInParent<MaterialRandomizerInterface>()).ToArray();
                    else
                        combinedMaterialRandomizers = rend.gameObject.GetComponentsInParent<MaterialRandomizerInterface>();//linkedMaterialRandomizers contain all randomizers from the children but only parent randomizers need to be used

                    //Run all randomizers, each runs its part for this update type
                    foreach (MaterialRandomizerInterface randomizer in combinedMaterialRandomizers.OrderByDescending(o => o.getPriority()))
                        if (randomizer.isActiveAndEnabled)
                            randomizer.RandomizeMaterial(textures, ref rng, updateType);

                    //Submit the changes done by the randomizers to the GPU
                    textures.linkpropertyBlock();
                }
            }
        }
    }

    // Phases: Object (the instance step), MaterialBase (new materials) and MaterialDefect (defects on the materials of the
    // current objects, on top of earlier defects). The exporter runs MaterialBase before MaterialDefect (with split defect
    // rendering MaterialDefect after the render without defects). With an object randomizer on the same GameObject, that one
    // disables this randomizer and passes these phases on (Object after the respawn).
    // Other phases go to the base class: the Material phase (the main GUI button) runs Randomize below.
    public override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator, MainRandomizerData.RandomizerTypes phase)
    {
        if (subjectInstances == null)
            initialize(ref subjectInstances);

        if (phase == MainRandomizerData.RandomizerTypes.Object)
            randomizeObjectPass(ref rng);
        else if (phase == MainRandomizerData.RandomizerTypes.MaterialBase 
              || phase == MainRandomizerData.RandomizerTypes.MaterialDefect)
            randomizeMaterialPass(ref rng, phase);
        else if(phase == MainRandomizerData.RandomizerTypes.Material)
            Randomize(ref rng, sceneIterator); //GUI call

        resetFrameAccumulation();
    }

    // Material phase (e.g. the button of this randomizer in the GUI): new materials and defects
    protected override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator)
    {
        if (subjectInstances == null)
            initialize(ref subjectInstances);

        randomizeObjectPass(ref rng);
        randomizeMaterialPass(ref rng, MainRandomizerData.RandomizerTypes.MaterialBase);
        randomizeMaterialPass(ref rng, MainRandomizerData.RandomizerTypes.MaterialDefect);

        resetFrameAccumulation();
    }


    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }

    [System.Obsolete]
    public override List<GameObject> getExportObjects()
    {
        if (subjectInstances != null)
            return subjectInstances;
        else
            return new List<GameObject>();
    }
}
