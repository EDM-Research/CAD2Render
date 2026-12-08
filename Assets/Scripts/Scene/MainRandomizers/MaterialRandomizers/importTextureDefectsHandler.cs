using Assets.Scripts.io;
using UnityEngine;

public class importTextureDefectsHandler : MaterialRandomizerInterface
{
    public ImportTextureDefectsData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    public override int getPriority() { return 100; }

    private ComputeShader maskToDefectShader;
    private Texture[] colorTextures = new Texture[0];
    private Texture[] defectTextures = new Texture[0];

    public void Awake()
    {
        if (!checkSettings())
            return;
        maskToDefectShader = MyResourceManager.loadComputeShader("MaskToDefectShader");


        colorTextures = MyResourceManager.LoadAll<Texture>(dataset.TexturesPath);
        defectTextures = MyResourceManager.LoadAll<Texture>(dataset.DefectTexturesPath);

        // the textures are paired by index: with an empty folder or unequal counts the index would go out of range,
        // so the handler is switched off (the material randomizers skip switched off handlers)
        if (colorTextures.Length == 0 || defectTextures.Length != colorTextures.Length)
        {
            Debug.LogError($"importTextureDefectsHandler on {name} switched off: {colorTextures.Length} textures in '{dataset.TexturesPath}', " +
                           $"{defectTextures.Length} defect textures in '{dataset.DefectTexturesPath}' (needs the same number, at least 1)", this);
            enabled = false;
        }
    }

    protected override void RandomizeMaterialDefect(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        if (colorTextures.Length == 0 || defectTextures.Length != colorTextures.Length)
            return; // switched on again in the inspector: still nothing to pair
        int index = rng.IntRange(0, colorTextures.Length);
        textures.set(MaterialTextures.MapTypes.colorMap, colorTextures[index], Color.white);

        int kernelHandle = maskToDefectShader.FindKernel("CSMain");

        var defectMap = textures.ensureExistence(MaterialTextures.MapTypes.defectMap, textures.falseColor != null ? textures.falseColor.falseColor : Color.black);
        maskToDefectShader.SetTexture(kernelHandle, "defectMask", defectMap);
        maskToDefectShader.SetTexture(kernelHandle, "defectInTexture", defectTextures[index]);
        maskToDefectShader.SetFloat("defectTypeAlpha", FalseColor.DefectAlpha(FalseColor.RegisterDefectType(dataset.name)));

        maskToDefectShader.Dispatch(kernelHandle, (textures.resolution.x + 7) / 8, (textures.resolution.y + 7) / 8, 1);
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
