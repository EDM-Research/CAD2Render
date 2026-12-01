using Assets.Scripts.io.BOP;
using System.Collections;
using UnityEngine;


[AddComponentMenu("Cad2Render/MaterialRandomizers/HSV Offset")]
public class HSVOffsetHandler : MaterialRandomizerInterface
{
    //private RandomNumberGenerator rng;
    public HSVOffsetData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    // Only the first property the material has is changed. _Color is last: HDRP/Lit also has it, but does not render with it
    // (and the defect randomizers use it as fill color when there is no color map).
    private static readonly string[] colorProperties = {
        "baseColorFactor", // glTF shaders
        "_BaseColor",      // HDRP/Lit
        "_ColorTint", "_PaintColor", "_Color", // custom shader graphs
    };

    private Vector3 generateRandomOffset(ref RandomNumberGenerator rng)
    {
        float H = rng.Range(-dataset.H_maxOffset, +dataset.H_maxOffset);
        float S = rng.Range(-dataset.S_maxOffset, +dataset.S_maxOffset);
        float V = rng.Range(-dataset.V_maxOffset, +dataset.V_maxOffset);
        return new Vector3(H, S, V);
    }

    private static void applyOffset(MaterialTextures textures, string property, Vector3 offset)
    {
        Color color = textures.GetCurrentLinkedColor(property);
        textures.newProperties.SetColor(property, offsetColor(color, offset));
    }

    private static Color offsetColor(Color baseColor, Vector3 offset)
    {
        float H, S, V;
        Color.RGBToHSV(baseColor, out H, out S, out V);

        H = H * 360.0f + offset.x;
        S = S * 100.0f + offset.y;
        V = V * 100.0f + offset.z;

        if (H < 0.0f)
            H = H + 360.0f;
        if (H >= 360.0f)
            H = H - 360.0f;
        S = Mathf.Min(S, 100.0f);
        S = Mathf.Max(S, 0.0f);
        V = Mathf.Min(V, 100.0f);
        V = Mathf.Max(V, 0.0f);

        Color result = Color.HSVToRGB(H / 360.0f, S / 100.0f, V / 100.0f);
        result.a = baseColor.a; // HSVToRGB always returns alpha 1
        return result;
    }

    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        // one offset per material, so all layers of a LayeredLit material shift together
        Vector3 offset = generateRandomOffset(ref rng);
        Material material = textures.rend.materials[textures.materialIndex];

        if (material.shader.name == "HDRP/LayeredLit")
        {
            // the layers made by ConvertToLayeredLit: the base and the defect layer
            applyOffset(textures, "_BaseColor0", offset);
            applyOffset(textures, "_BaseColor1", offset);
            return;
        }

        foreach (string property in colorProperties)
            if (material.HasColor(property))
            {
                applyOffset(textures, property, offset);
                return;
            }
        Debug.LogWarning("HSV offset: shader " + material.shader.name + " of material " + material.name + " has no supported color property.");
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}