using System.Collections.Generic;
using System.Linq;
using UnityEngine;



[AddComponentMenu("Cad2Render/MaterialRandomizers/MissingPartHandler")]
public class MissingPartHandler : MaterialRandomizerInterface
{

    public override int getPriority() { return -10000; }

    public MissingPartData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    // Missing or not, per GameObject with a renderer. Decided in RandomizeSingleInstance, applied in RandomizeMaterialDefect
    private Dictionary<GameObject, bool> missingParts = new Dictionary<GameObject, bool>();
    // Colliders of the missing parts (key: the sub object, or the instance with applyOnInstance)
    private Dictionary<GameObject, Collider[]> missingColliders = new Dictionary<GameObject, Collider[]>();
    // Colliders this handler disabled, so exactly those are enabled again later
    private HashSet<Collider> disabledColliders = new HashSet<Collider>();

    // Runs when the objects are (re)spawned: decide which parts go missing. Nothing changes yet:
    // RandomizeMaterialBase (before physics) switches their colliders off, RandomizeMaterialDefect hides them.
    // So when the materials are not randomized, the parts stay as they are.
    public override void RandomizeSingleInstance(GameObject instance, ref RandomNumberGenerator rng)
    {
        forgetDestroyed();
        Renderer[] renderers = instance.GetComponentsInChildren<Renderer>();

        // undo the previous decision for this object
        missingColliders.Remove(instance);
        foreach (Renderer rend in renderers)
        {
            missingParts.Remove(rend.gameObject);
            missingColliders.Remove(rend.gameObject);
            if (rend.gameObject.layer == LayerMask.NameToLayer("DefectMissingPart"))
                rend.gameObject.layer = LayerMask.NameToLayer("Default");
        }

        if (dataset.applyOnInstance)
        {
            // one draw for the whole object, all its colliders go (a collider on the root belongs to the whole object)
            bool missing = rng.Next() < dataset.missingChance;
            foreach (Renderer rend in renderers)
                missingParts[rend.gameObject] = missing;
            if (missing)
                missingColliders[instance] = instance.GetComponentsInChildren<Collider>();
        }
        else
        {
            // one draw per sub object, only the colliders on that sub object itself go
            foreach (Renderer rend in renderers)
            {
                bool missing = rng.Next() < dataset.missingChance;
                missingParts[rend.gameObject] = missing;
                if (missing)
                    missingColliders[rend.gameObject] = rend.gameObject.GetComponents<Collider>();
            }
        }
    }

    // Runs before physics: the colliders of the missing parts go off, so the physics already behaves as if the parts are gone,
    // and the part is shown again (the MaterialDefect phase after it hides it). The decisions stay while the objects stay.
    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (textures.rend.gameObject.layer == LayerMask.NameToLayer("DefectMissingPart"))
            textures.rend.gameObject.layer = LayerMask.NameToLayer("Default");
        updateColliders();
    }

    // Called for every material slot; all slots of a sub object share the decision of that sub object
    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        GameObject part = textures.rend.gameObject;
        FalseColor ownFalseColor = part.GetComponent<FalseColor>();
        if (ownFalseColor != null)
            ownFalseColor.falseColor = ColorEncoding.GetColorByIndex(textures.falseColor.objectId);

        bool missing;
        missingParts.TryGetValue(part, out missing); // false when this part was not decided (e.g. not under the instance)

        if (missing)
        {
            part.layer = LayerMask.NameToLayer("DefectMissingPart");
            if (part != textures.falseColor.gameObject)
            {
                //if this is a childobject, use a false color component on the child with the same properties as the parent so the defect flag in the falsecolor is not propagated to other siblings
                //(reuse the one an earlier material slot of this part added)
                var previousFalseColor = textures.falseColor;
                textures.falseColor = ownFalseColor != null ? ownFalseColor : part.AddComponent<FalseColor>();
                textures.falseColor.objectId = previousFalseColor.objectId;
                textures.falseColor.exportIndex = previousFalseColor.exportIndex;
                textures.falseColor.falseColor = previousFalseColor.falseColor;
            }
            textures.falseColor.falseColor.a = FalseColor.DefectAlpha(FalseColor.RegisterDefectType(dataset.name)); // the whole part is the defect
            if (textures.get(MaterialTextures.MapTypes.defectMap) != null)
                textures.set(MaterialTextures.MapTypes.defectMap, null, textures.falseColor.falseColor);
        }
        else if (part.layer == LayerMask.NameToLayer("DefectMissingPart"))
        {
            part.layer = LayerMask.NameToLayer("Default");
        }

    }

    // Colliders of the missing parts off, everything else this handler switched off back on.
    // Colliders that were already off (by something else) are left alone.
    private void updateColliders()
    {
        var wanted = new HashSet<Collider>();
        foreach (Collider[] colliders in missingColliders.Values)
            foreach (Collider collider in colliders)
                if (collider != null)
                    wanted.Add(collider);

        foreach (Collider collider in disabledColliders.ToList())
        {
            if (collider == null)
                disabledColliders.Remove(collider);
            else if (!wanted.Contains(collider))
            {
                collider.enabled = true;
                disabledColliders.Remove(collider);
            }
        }
        foreach (Collider collider in wanted)
        {
            if (collider.enabled)
            {
                collider.enabled = false;
                disabledColliders.Add(collider);
            }
        }
    }

    // forget parts that were destroyed (e.g. respawned objects)
    private void forgetDestroyed()
    {
        foreach (var destroyed in missingColliders.Keys.Where(key => key == null).ToList())
            missingColliders.Remove(destroyed);
        foreach (var destroyed in missingParts.Keys.Where(key => key == null).ToList())
            missingParts.Remove(destroyed);
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
