using SneakySquirrelLabs.MinMaxRangeAttribute;
using UnityEngine;

[CreateAssetMenu(fileName = "Untitled Dataset", menuName = "Cad2Render/Material randomizer Data/New Orange Peel Generation data")]
public class OrangePeelGenerationData : ScriptableObject
{
    [Header("Zones (where the orange peel appears)")]
    [Tooltip("Size of the zones: roughly how many zone features fit across the texture. Lower = larger patches.")]
    public float zoneScale = 3.0f;
    [Tooltip("Number of noise octaves of the zones. More = more ragged zone borders.")]
    [Range(1, 8)]
    public int zoneOctaves = 2;
    [MinMaxRange(0, 1, 3)]
    [Tooltip("Zone noise threshold, drawn per material. Lower = more of the surface gets orange peel (0 = everywhere).")]
    public Vector2 zoneCutoff = new Vector2(0.4f, 0.5f);
    [Range(0.001f, 1f)]
    [Tooltip("Width of the fade from no peel to full peel at the zone border (in noise units).")]
    public float zoneSoftness = 0.3f;

    [Header("Peel (the bumps inside the zones)")]
    [Tooltip("Number of peel bumps across the texture. Keep a bump at least ~4 texels wide: frequency <= resolution / 4.")]
    public float peelFrequency = 300.0f;
    [Range(1, 4)]
    [Tooltip("Number of noise octaves of the peel. 1-2 gives the typical smooth orange peel waviness.")]
    public int peelOctaves = 2;
    [MinMaxRange(0, 1, 3)]
    [Tooltip("Strength of the peel normals (tilt of the surface), drawn per material.")]
    public Vector2 peelStrength = new Vector2(0.02f, 0.06f);
    [Range(0, 1)]
    [Tooltip("Peel applied everywhere, as a fraction of the peel strength. Real paint always has a little orange peel; the zones are where it is stronger. Not annotated.")]
    public float basePeelStrength = 0.25f;

    [Header("Surface")]
    [Tooltip("Write the peel into the normal map.")]
    public bool changeNormalMap = true;
    [Tooltip("Lower the smoothness in the zones (mask map alpha).")]
    public bool changeMaskMap = true;
    [Range(0, 1)]
    [Tooltip("Relative smoothness reduction at full peel strength.")]
    public float smoothnessReduction = 0.1f;

    [Header("Annotation")]
    [Range(0, 1)]
    [Tooltip("Peel intensity (0-1) above which a pixel is annotated as defect in the defect map.")]
    public float defectCutoff = 0.5f;
}
