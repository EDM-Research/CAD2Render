//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using UnityEngine;
using System.IO;
using static Substance.Game.NativeCallbacks;
//using Pngcs.Unity;

public class ImageSaver
{
    private RenderTexture renderTexSRGB;
    private RenderTexture renderTexLin;

    private RenderTexture arraySlice;
    // single channel images (masks, depth) keep their full precision: an 8 bit intermediate would round
    // the values to multiples of 1/255 (the defect masks store the defect type id as value / 65535)
    private RenderTexture arraySliceFloat;
    private RenderTexture renderTexSingle16;
    private RenderTexture renderTexSingleFloat;

    private Texture2D saveTexture;
    private Texture2D saveTextureFloat;
    private Texture2D saveSingleChannelTexture;
    private Texture2D saveSingleChannelTextureFloat;
    private Texture2D saveSingleChannelTexture8; // 8 bit single channel png (defect masks: 128 + defect type id)

    public enum Extension { png, jpg, exr };

    public ImageSaver(int width, int height)
    {
        renderTexSRGB = new RenderTexture(width, height, 0, RenderTextureFormat.Default, RenderTextureReadWrite.sRGB);
        renderTexSRGB.Create();
        renderTexLin = new RenderTexture(width, height, 0, RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
        renderTexLin.Create();

        arraySlice = new RenderTexture(width, height, 0, RenderTextureFormat.Default, RenderTextureReadWrite.Linear);
        arraySlice.Create();
        arraySliceFloat = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        arraySliceFloat.Create();
        renderTexSingle16 = new RenderTexture(width, height, 0, RenderTextureFormat.R16, RenderTextureReadWrite.Linear);
        renderTexSingle16.Create();
        renderTexSingleFloat = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
        renderTexSingleFloat.Create();

        saveTexture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        saveTextureFloat = new Texture2D(width, height, TextureFormat.RGBAFloat, false);
        saveSingleChannelTextureFloat = new Texture2D(width, height, TextureFormat.RFloat, false);
        saveSingleChannelTexture = new Texture2D(width, height, TextureFormat.R16, false);
        saveSingleChannelTexture8 = new Texture2D(width, height, TextureFormat.R8, false);
    }

    public void SaveArray(RenderTexture renderTex, int depth, string filename, Extension outputExt, bool gammaCorrection, bool singleChannel = false, bool eightBit = false)
    {
        for(int i = 0; i < depth; ++i)
        {
            RenderTexture slice = singleChannel ? arraySliceFloat : arraySlice;
            Graphics.Blit(renderTex, slice, i, 0);
            Save(slice, filename + '_' + (i+1).ToString("D6"), outputExt, gammaCorrection, singleChannel, eightBit);
        }
    }

    public void Save(Texture texture, string filename, Extension outputExt, bool gammaColorSpace, bool singleChannel = false)
    {
        if (texture == null)
            return;

        RenderTexture saveTexture = gammaColorSpace ? renderTexSRGB : renderTexLin;
        Graphics.Blit(texture, saveTexture);
        Save(saveTexture, filename, outputExt, gammaColorSpace, singleChannel);
    }

    // eightBit: a single channel png/jpg is written with 8 bits per pixel instead of 16 (pixel value = round(value * 255))
    public void Save(RenderTexture renderTex, string filename, Extension outputExt, bool gammaColorSpace, bool singleChannel = false, bool eightBit = false)
    {
        if (renderTex == null)
            return;
        var oldRT = RenderTexture.active;

        if (gammaColorSpace)
        {
            Graphics.Blit(renderTex, renderTexSRGB);
            RenderTexture.active = renderTexSRGB;
        }
        else if (singleChannel && !(eightBit && outputExt != Extension.exr))
        {
            RenderTexture single = outputExt == Extension.exr ? renderTexSingleFloat : renderTexSingle16;
            Graphics.Blit(renderTex, single);
            RenderTexture.active = single;
        }
        else { 
            Graphics.Blit(renderTex, renderTexLin);
            RenderTexture.active = renderTexLin;
        }

        Texture2D saveTextureReference = singleChannel ? (eightBit ? saveSingleChannelTexture8 : saveSingleChannelTexture) : saveTexture;
        if(outputExt == Extension.exr)
            saveTextureReference = singleChannel ? saveSingleChannelTextureFloat : saveTextureFloat;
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
}