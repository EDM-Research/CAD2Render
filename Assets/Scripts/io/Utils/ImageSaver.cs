//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using UnityEngine;
using UnityEngine.Experimental.Rendering;
using System.IO;
using System.Collections.Generic;
using static Substance.Game.NativeCallbacks;
//using Pngcs.Unity;

public class ImageSaver
{
    // One saver per resolution, shared by all exporters (Save is synchronous, so sharing is safe). Get one with Get.
    private static readonly Dictionary<Vector2Int, ImageSaver> savers = new Dictionary<Vector2Int, ImageSaver>();

    // The saver for images of this size. A texture of another size is scaled to it when saved.
    public static ImageSaver Get(int width, int height)
    {
        if (width <= 0 || height <= 0)
            throw new System.ArgumentOutOfRangeException(nameof(width), $"ImageSaver: invalid resolution {width} x {height}");
        var size = new Vector2Int(width, height);
        if (!savers.TryGetValue(size, out ImageSaver saver))
        {
            saver = new ImageSaver(width, height);
            savers.Add(size, saver);
        }
        return saver;
    }

    // The saver for the size of this texture, so it is saved without scaling
    public static ImageSaver Get(Texture texture)
    {
        return Get(texture.width, texture.height);
    }

    // Frees the buffers of all savers (they are made again on the next Get)
    public static void ReleaseAll()
    {
        foreach (var saver in savers.Values)
            saver.release();
        savers.Clear();
    }

    private readonly int width;
    private readonly int height;

    // The buffers are made on first use: a saver only holds the formats it saves (a 4k float buffer alone is 256 MB)
    private RenderTexture renderTexSRGB;
    private RenderTexture renderTexLin;
    private RenderTexture renderTexFloat; // rgb exr: linear float, keeps HDR values
    private bool warnedAboutHdr = false;

    private RenderTexture arraySlice;
    // single channel images (masks, depth) keep their full precision: an 8 bit intermediate would round
    // the values to multiples of 1/255 (depth); the defect masks are saved with 8 bits (saveSingleChannelTexture8)
    private RenderTexture arraySliceFloat;
    private RenderTexture renderTexSingle16;
    private RenderTexture renderTexSingleFloat;
    private RenderTexture luminanceTex; // SaveLuminance: one channel float, before it goes through Save
    private static Material luminanceMaterial;

    private Texture2D saveTexture;
    private Texture2D saveTextureFloat;
    private Texture2D saveSingleChannelTexture;
    private Texture2D saveSingleChannelTextureFloat;
    private Texture2D saveSingleChannelTexture8; // 8 bit single channel png (defect masks: 0 = no defect, 255 - defect type id, see FalseColor)

    private RenderTexture RenderTexSRGB => renderTarget(ref renderTexSRGB, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB);
    private RenderTexture RenderTexLin => renderTarget(ref renderTexLin, RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
    private RenderTexture RenderTexFloat => renderTarget(ref renderTexFloat, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
    private RenderTexture ArraySlice => renderTarget(ref arraySlice, RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
    private RenderTexture ArraySliceFloat => renderTarget(ref arraySliceFloat, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
    private RenderTexture RenderTexSingle16 => renderTarget(ref renderTexSingle16, RenderTextureFormat.R16, RenderTextureReadWrite.Linear);
    private RenderTexture RenderTexSingleFloat => renderTarget(ref renderTexSingleFloat, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
    private RenderTexture LuminanceTex => renderTarget(ref luminanceTex, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);

    private Texture2D SaveTexture => readbackTexture(ref saveTexture, TextureFormat.RGBA32);
    private Texture2D SaveTextureFloat => readbackTexture(ref saveTextureFloat, TextureFormat.RGBAFloat);
    private Texture2D SaveSingleChannelTexture => readbackTexture(ref saveSingleChannelTexture, TextureFormat.R16);
    private Texture2D SaveSingleChannelTextureFloat => readbackTexture(ref saveSingleChannelTextureFloat, TextureFormat.RFloat);
    private Texture2D SaveSingleChannelTexture8 => readbackTexture(ref saveSingleChannelTexture8, TextureFormat.R8);

    public enum Extension { png, jpg, exr };

    private ImageSaver(int width, int height)
    {
        this.width = width;
        this.height = height;
    }

    private RenderTexture renderTarget(ref RenderTexture texture, RenderTextureFormat format, RenderTextureReadWrite readWrite)
    {
        if (texture == null)
            texture = new RenderTexture(width, height, 0, format, readWrite);
        if (!texture.IsCreated())
            texture.Create();
        return texture;
    }

    private Texture2D readbackTexture(ref Texture2D texture, TextureFormat format)
    {
        if (texture == null)
            texture = new Texture2D(width, height, format, false);
        return texture;
    }

    private void release()
    {
        foreach (var texture in new[] { renderTexSRGB, renderTexLin, renderTexFloat, arraySlice, arraySliceFloat, renderTexSingle16, renderTexSingleFloat, luminanceTex })
        {
            if (texture == null)
                continue;
            if (RenderTexture.active == texture)
                RenderTexture.active = null;
            texture.Release();
            destroy(texture);
        }
        foreach (var texture in new[] { saveTexture, saveTextureFloat, saveSingleChannelTexture, saveSingleChannelTextureFloat, saveSingleChannelTexture8 })
            if (texture != null)
                destroy(texture);
        renderTexSRGB = renderTexLin = renderTexFloat = arraySlice = arraySliceFloat = renderTexSingle16 = renderTexSingleFloat = luminanceTex = null;
        saveTexture = saveTextureFloat = saveSingleChannelTexture = saveSingleChannelTextureFloat = saveSingleChannelTexture8 = null;
    }

    private static void destroy(Object obj)
    {
        if (Application.isPlaying)
            Object.Destroy(obj);
        else
            Object.DestroyImmediate(obj);
    }

    public void SaveArray(RenderTexture renderTex, int depth, string filename, Extension outputExt, bool gammaCorrection, bool singleChannel = false, bool eightBit = false)
    {
        for(int i = 0; i < depth; ++i)
        {
            RenderTexture slice = singleChannel ? ArraySliceFloat : ArraySlice;
            Graphics.Blit(renderTex, slice, i, 0);
            Save(slice, filename + '_' + (i+1).ToString("D6"), outputExt, gammaCorrection, singleChannel, eightBit);
        }
    }

    // Any texture (render texture or texture asset): it is blitted into one of the saver's own render textures, never
    // onto itself. exr is always written as linear float (gammaColorSpace only applies to png/jpg), so it keeps HDR values.
    // eightBit: a single channel png/jpg is written with 8 bits per pixel instead of 16 (pixel value = round(value * 255))
    // singleChannel keeps only the red channel: it is meant for data that is already one channel (depth, masks).
    // To save a color image as grayscale use SaveLuminance (with gammaColorSpace a png also only gets 8 bit precision here).
    public void Save(Texture renderTex, string filename, Extension outputExt, bool gammaColorSpace, bool singleChannel = false, bool eightBit = false)
    {
        if (renderTex == null)
            return;
        if (gammaColorSpace)
            warnIfHdr(renderTex, filename, outputExt);
        var oldRT = RenderTexture.active;

        RenderTexture target;
        if (outputExt == Extension.exr)
            target = singleChannel ? RenderTexSingleFloat : RenderTexFloat;
        else if (gammaColorSpace)
            target = RenderTexSRGB;
        else if (singleChannel && !eightBit)
            target = RenderTexSingle16;
        else
            target = RenderTexLin;
        Graphics.Blit(renderTex, target);
        RenderTexture.active = target;

        Texture2D saveTextureReference;
        if (outputExt == Extension.exr)
            saveTextureReference = singleChannel ? SaveSingleChannelTextureFloat : SaveTextureFloat;
        else
            saveTextureReference = singleChannel ? (eightBit ? SaveSingleChannelTexture8 : SaveSingleChannelTexture) : SaveTexture;
        saveTextureReference.ReadPixels(new Rect(0, 0, RenderTexture.active.width, RenderTexture.active.height), 0, 0);
        saveTextureReference.Apply();
        RenderTexture.active = oldRT;

        byte[] bytes = null;
        switch (outputExt)
        {
            case Extension.png:
                bytes = saveTextureReference.EncodeToPNG();
                break;
            case Extension.jpg:
                bytes = ImageConversion.EncodeToJPG(saveTextureReference, 100);
                break;
            case Extension.exr:
                bytes = ImageConversion.EncodeToEXR(saveTextureReference, Texture2D.EXRFlags.OutputAsFloat);
                break;
        }
        File.WriteAllBytes(filename + "." + outputExt.ToString().Substring(0,3), bytes);
    }

    // Grayscale version of a color image as a single channel file: luminance Y = 0.2126 R + 0.7152 G + 0.0722 B,
    // computed from linear color. png/jpg: sRGB encoded when gammaColorSpace is set (16 bit png unless eightBit).
    // exr: linear float, keeps values above 1.
    public void SaveLuminance(Texture renderTex, string filename, Extension outputExt, bool gammaColorSpace, bool eightBit = false)
    {
        if (renderTex == null)
            return;
        if (luminanceMaterial == null)
        {
            var shader = Shader.Find("Hidden/Cad2Render/Luminance");
            if (shader == null)
            {
                Debug.LogError("ImageSaver: shader Hidden/Cad2Render/Luminance not found, mono image not saved: " + filename);
                return;
            }
            luminanceMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (gammaColorSpace)
            warnIfHdr(renderTex, filename, outputExt);

        bool encode = gammaColorSpace && outputExt != Extension.exr;
        luminanceMaterial.SetFloat("_GammaEncode", encode ? 1.0f : 0.0f);
        var oldRT = RenderTexture.active; // Blit leaves the destination active
        Graphics.Blit(renderTex, LuminanceTex, luminanceMaterial);
        RenderTexture.active = oldRT;
        // the gamma is already applied in the shader, so Save copies the value as it is
        Save(LuminanceTex, filename, outputExt, false, true, eightBit);
    }

    // images (gamma encoded output) in a HDR format lose everything above 1 in an 8 bit png/jpg
    private void warnIfHdr(Texture renderTex, string filename, Extension outputExt)
    {
        if (outputExt == Extension.exr || warnedAboutHdr || !GraphicsFormatUtility.IsHDRFormat(renderTex.graphicsFormat))
            return;
        Debug.LogWarning($"Saving a HDR image as {outputExt}: values above 1 are clipped and there is no tonemapping. " +
                         $"Use exr as output extension, or switch off Render HDR in the export settings. ({filename})");
        warnedAboutHdr = true;
    }
}