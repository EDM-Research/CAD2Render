using UnityEngine;

[AddComponentMenu("Cad2Render/MaterialRandomizers/DefectMaterialIndexHandler")]
public class DefectMaterialIndexHandler : MaterialRandomizerInterface
{

    [Tooltip("Material slot that is a defect.")]
    public int defectIndex = 0;
    [Tooltip("Name of the defect type in defect_types.json.")]
    public string defectName = "defect material";
    public override int getPriority() { return 50; }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (textures.materialIndex != defectIndex || textures.falseColor == null)
            return;

        // in the defect map of this slot: the false color is shared by all slots and renderers of the object
        Color color = textures.falseColor.falseColor;
        color.a = FalseColor.DefectAlpha(FalseColor.RegisterDefectType(defectName));
        textures.set(MaterialTextures.MapTypes.defectMap, null, color); // the whole slot is the defect
    }
}
