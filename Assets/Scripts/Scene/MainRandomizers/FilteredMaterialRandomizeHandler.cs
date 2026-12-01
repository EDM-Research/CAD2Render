using System;
using UnityEngine;

/// <summary>
/// Main material randomizer whose own material randomizers (on this GameObject and its children) are only applied to
/// materials of the spawned instances whose name contains one of the filter texts, e.g. defects only on "carpaint".
/// Randomizers inside the spawned instances themselves still run on all their materials.
/// </summary>
[AddComponentMenu("Cad2Render/MaterialRandomizers/Filtered Main Material Randomizer", 1)]
public class FilteredMaterialRandomizeHandler : MaterialRandomizeHandler
{
    [Tooltip("Only apply the randomizers of this object to materials whose name contains one of these texts (case insensitive). Empty: all materials.")]
    public string[] onlyMaterialsContaining = { "carpaint" };

    protected override bool useLinkedRandomizers(Renderer rend, int materialIndex)
    {
        if (onlyMaterialsContaining == null || onlyMaterialsContaining.Length == 0)
            return true;
        Material material = rend.sharedMaterials[materialIndex];
        if (material == null)
            return false;
        foreach (string text in onlyMaterialsContaining)
            if (!string.IsNullOrEmpty(text) && material.name.IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }
}
