using Assets.Scripts.io.BOP;
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public abstract class MaterialRandomizerInterface : MonoBehaviour
{
    // Runs the part of this randomizer for the update type: MaterialBase or MaterialDefect. Called by the material
    // randomizer on every material for every renderer of the game object and its children.
    public void RandomizeMaterial(MaterialTextures textures, ref RandomNumberGenerator rng, MainRandomizerData.RandomizerTypes updateType)
    {
        if (!checkSettings())
            return;
        if (updateType == MainRandomizerData.RandomizerTypes.MaterialBase)
            RandomizeMaterialBase(textures, ref rng);
        else if (updateType == MainRandomizerData.RandomizerTypes.MaterialDefect)
            RandomizeMaterialDefect(textures, ref rng);
    }

    // Everything that is not a defect (MaterialBase update). Also the place to put the material in its "no defect" state
    // (e.g. a neutral LayeredLit layer mask) and to prepare what physics must already see (e.g. no colliders on a part that will go missing).
    protected virtual void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng) { return; }
    // The defects (MaterialDefect update), on the materials of the last MaterialBase update.
    protected virtual void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng) { return; }

    //used to determine the order of the material randomizers (higher == first executed)
    public virtual int getPriority() { return 0; }

    /***
     * This methode is called once on each gameobject by the material randomizer (when the objects spawn, or with the
     * MaterialBase update for objects that are not spawned by an object randomizer)
     * The instance parameter will be either the gameObject that is inside the subjectList of the  material randomizer or the gameObject that is linked to this randomizer
     * This methode is called before the RandomizeMaterialBase methode
     */
    public virtual void RandomizeSingleInstance(GameObject instance, ref RandomNumberGenerator rng) { return; }
    // All settings assets this randomizer uses (entries can be null), written to the metadata of the exported dataset
    public virtual ScriptableObject[] getDataset() { return new ScriptableObject[0]; }
    // The first settings asset of getDataset is the randomizer's own: without it the randomizer can't run. Then it logs an
    // error, switches itself off and returns false.
    public bool checkSettings()
    {
        ScriptableObject[] settings = getDataset();
        if (settings.Length == 0 || settings[0] != null)
            return true;
        Debug.LogError($"{GetType().Name} on '{name}': no settings asset is linked, it is switched off.", this);
        enabled = false;
        return false;
    }
}
