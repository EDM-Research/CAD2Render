//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

//[RequireComponent(typeof(Renderer))]
public class FalseColor : MonoBehaviour
{
    public Color falseColor = new Color(0f, 1.0f, 0f, 1f);
    public Texture falseColorTex { get; set; } = null;
    public Vector4 scaleOffset { get; set; } = new Vector4(1, 1, 0, 0);
    public int uvSet { get; set; } = 0; // UV set (0-3) used to sample falseColorTex
    public int objectId  = -1;
    public bool renderOnTop = false;
    // position of the object in the export list of the current image (the slice of its unoccluded mask), -1: not exported
    public int exportIndex { get; set; } = -1;

    // ---- defect types
    // Defect generators register the name of their defect data asset and get an id (1-63). The id is stored per pixel in
    // the alpha of the defect map (see DefectAlpha). The BOP defect masks (8 bit) contain 255 - id on defect pixels and 0
    // elsewhere, with the id -> name table in defect_types.json. Bit 7 is set on every defect pixel, bit 6 (the visible flag)
    // is cleared by the defect visibility check for defects that do not change the render: 191 - id.
    public const int MaxDefectTypeId = 63;
    public const int UnknownDefectTypeId = 0; // defects from a generator that did not register a type (exported as 255)
    public const string UnknownDefectTypeName = "unknown";
    private static readonly Dictionary<string, int> defectTypeIds = new Dictionary<string, int>();
    private static bool warnedTooManyDefectTypes = false;

    /// <summary>Id of the defect type with this name (the defect data asset name), registered on first use.</summary>
    public static int RegisterDefectType(string defectName)
    {
        if (string.IsNullOrEmpty(defectName))
            defectName = "unnamed";
        if (defectTypeIds.TryGetValue(defectName, out int id))
            return id;
        if (defectTypeIds.Count >= MaxDefectTypeId)
        {
            if (!warnedTooManyDefectTypes)
                Debug.LogWarning($"More than {MaxDefectTypeId} defect types registered, '{defectName}' and later types are exported as '{UnknownDefectTypeName}' ({UnknownDefectTypeId}).");
            warnedTooManyDefectTypes = true;
            return UnknownDefectTypeId;
        }
        id = 1; // 0 = unknown type
        while (defectTypeIds.ContainsValue(id))
            ++id;
        defectTypeIds.Add(defectName, id);
        return id;
    }

    /// <summary>Registers a defect type with the id it already has (e.g. in a dataset that is resumed).</summary>
    public static void RegisterDefectType(string defectName, int id)
    {
        if (id > UnknownDefectTypeId && id <= MaxDefectTypeId)
            defectTypeIds[defectName] = id;
    }

    /// <summary>Forget all defect types. Defects that are already in the scene keep their old id until they are randomized again.</summary>
    public static void ClearDefectTypes()
    {
        defectTypeIds.Clear();
        warnedTooManyDefectTypes = false;
    }

    /// <summary>
    /// Defect map alpha of a defect pixel of this type. The alpha byte: bit 7 = 1 no defect / 0 defect (255 = no defect),
    /// bit 6 reserved for a flag, bits 0-5 = defect type id. So a defect is always alpha &lt; 0.5.
    /// </summary>
    public static float DefectAlpha(int defectTypeId)
    {
        return (defectTypeId & 0x3F) / 255.0f;
    }

    /// <summary>All registered defect types (id -> name), including the unknown type.</summary>
    public static SortedDictionary<int, string> GetDefectTypes()
    {
        var types = new SortedDictionary<int, string>();
        foreach (var pair in defectTypeIds)
            types[pair.Value] = pair.Key;
        types[UnknownDefectTypeId] = UnknownDefectTypeName;
        return types;
    }

    [Obsolete("Use ApplyFalseColorProperties instead")]
    public void SetColor(Color newColor)
    {
        falseColor = newColor;

        Renderer rend;
        TryGetComponent<Renderer>(out rend);

        if (rend == null)
            return;

        var propertyBlock = new MaterialPropertyBlock();
        for (int materialIndex = 0; materialIndex < rend.materials.Length; ++materialIndex)
        {
            rend.GetPropertyBlock(propertyBlock, materialIndex);

            ApplyFalseColorProperties(propertyBlock);

            rend.SetPropertyBlock(propertyBlock, materialIndex);
        }
    }

    public void ApplyFalseColorProperties(MaterialPropertyBlock propertyBlock)
    {
        propertyBlock.SetVector("_FalseColor", falseColor);
        propertyBlock.SetInt("_objectId", exportIndex);

        propertyBlock.SetFloat("_renderOnTop", renderOnTop ? 1.0f : 0.0f);

        if (falseColorTex == null)
            propertyBlock.SetFloat("_useFalseColorTex", -1.0f);
        else
        {
            propertyBlock.SetFloat("_useFalseColorTex", 1.0f);
            propertyBlock.SetTexture("_FalseColorTex", falseColorTex);
            propertyBlock.SetVector("_FalseColorTex_ST", scaleOffset);
            propertyBlock.SetFloat("_FalseColorUV", uvSet);

        }
    }
}
