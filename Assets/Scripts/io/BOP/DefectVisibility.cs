using System;
using System.Collections.Generic;
using UnityEngine;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;

namespace Assets.Scripts.io.BOP
{
    /// <summary>
    /// Decides per defect whether it is visible in the render, by comparing the render with defects to the render
    /// without defects of the same frame (MainExportData.splitDefectRendering). Port of compare_defects.py:
    ///  1. tolerant difference of the two renders (DefectVisibilityDiff.compute)
    ///  2. the defect mask of an object is grown by groupDilate; touching blobs form one defect group
    ///  3. score of a group = over its best 8-connected blob of (diff > pixelThreshold), the sum of
    ///     min(diff - pixelThreshold, scoreCap) per pixel (weighs height and size)
    ///  4. a group is visible if score >= scoreThreshold and something of (diff > pixelThreshold), eroded by
    ///     diffErode, lies in the group
    /// The pixel decisions are pure array code (no Unity calls), the GPU helpers are at the end.
    /// </summary>
    public static class DefectVisibility
    {
        public struct Settings
        {
            public int toleranceRadius;
            public float pixelThreshold;
            public float scoreThreshold;
            public float scoreCap;
            public int groupDilate;
            public int diffErode;
        }

        public struct DefectGroup
        {
            public int centerX, centerY;   // centroid of the grown group (texture coordinates, y up)
            public float score, peak;
            public int blobPixels;
            public bool visible;
        }

        public const byte VisibleFlag = 64; // second most significant bit of the defect mask value

        /// <summary>
        /// defect: defect mask value per pixel (0 = no defect). diff: tolerant difference per pixel.
        /// labels (out): group index + 1 per pixel of the grown defect mask, 0 elsewhere.
        /// </summary>
        public static List<DefectGroup> FindDefectGroups(byte[] defect, float[] diff, int width, int height, Settings s, out int[] labels)
        {
            int n = width * height;
            var isDefect = new bool[n];
            for (int i = 0; i < n; i++)
                isDefect[i] = defect[i] > 0;
            bool[] grown = Dilate(isDefect, width, height, s.groupDilate);
            int groupCount = Label8(grown, width, height, null, out labels);

            var above = new bool[n];
            for (int i = 0; i < n; i++)
                above[i] = diff[i] > s.pixelThreshold;
            bool[] core = Erode(above, width, height, s.diffErode);

            var groups = new DefectGroup[groupCount];
            var coreHit = new bool[groupCount];
            var sumX = new double[groupCount];
            var sumY = new double[groupCount];
            var count = new int[groupCount];
            for (int i = 0; i < n; i++)
            {
                int g = labels[i] - 1;
                if (g < 0)
                    continue;
                sumX[g] += i % width; sumY[g] += i / width; count[g]++;
                if (diff[i] > groups[g].peak)
                    groups[g].peak = diff[i];
                if (core[i])
                    coreHit[g] = true;
            }

            // blobs of (diff > threshold) inside each group; the best blob gives the score of the group
            var visited = new bool[n];
            var queue = new int[n];
            for (int start = 0; start < n; start++)
            {
                if (!above[start] || visited[start] || labels[start] == 0)
                    continue;
                int group = labels[start];
                float sum = 0; int pixels = 0;
                int head = 0, tail = 0;
                queue[tail++] = start; visited[start] = true;
                while (head < tail)
                {
                    int p = queue[head++];
                    sum += Math.Min(diff[p] - s.pixelThreshold, s.scoreCap);
                    pixels++;
                    int px = p % width, py = p / width;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = px + dx, y = py + dy;
                            if (x < 0 || y < 0 || x >= width || y >= height)
                                continue;
                            int q = y * width + x;
                            if (!visited[q] && above[q] && labels[q] == group)
                            {
                                visited[q] = true;
                                queue[tail++] = q;
                            }
                        }
                }
                int g = group - 1;
                if (sum > groups[g].score)
                {
                    groups[g].score = sum;
                    groups[g].blobPixels = pixels;
                }
            }

            var result = new List<DefectGroup>(groupCount);
            for (int g = 0; g < groupCount; g++)
            {
                var group = groups[g];
                group.centerX = (int)(sumX[g] / Math.Max(1, count[g]));
                group.centerY = (int)(sumY[g] / Math.Max(1, count[g]));
                group.visible = group.score >= s.scoreThreshold && coreHit[g];
                result.Add(group);
            }
            return result;
        }

        /// <summary>Clears the visible flag (bit 6) on the defect pixels of the groups that are not visible.</summary>
        public static void ApplyVisibility(byte[] defectMask, int[] labels, List<DefectGroup> groups)
        {
            for (int i = 0; i < defectMask.Length; i++)
            {
                int g = labels[i] - 1;
                if (defectMask[i] > 0 && g >= 0 && !groups[g].visible)
                    defectMask[i] = (byte)(defectMask[i] & ~VisibleFlag);
            }
        }

        // ---------------------------------------------------------------- morphology (square kernels, like cv2)

        public static bool[] Dilate(bool[] mask, int width, int height, int radius)
        {
            if (radius <= 0)
                return (bool[])mask.Clone();
            return BoxPass(BoxPass(mask, width, height, radius, true, true), width, height, radius, false, true);
        }

        // pixels outside the image do not erode (like cv2.erode with its default border)
        public static bool[] Erode(bool[] mask, int width, int height, int radius)
        {
            if (radius <= 0)
                return (bool[])mask.Clone();
            return BoxPass(BoxPass(mask, width, height, radius, true, false), width, height, radius, false, false);
        }

        // dilate: any true in the window; erode: all true in the window (inside the image)
        static bool[] BoxPass(bool[] src, int width, int height, int radius, bool horizontal, bool dilate)
        {
            var dst = new bool[src.Length];
            int lines = horizontal ? height : width, length = horizontal ? width : height;
            var prefix = new int[length + 1];
            for (int line = 0; line < lines; line++)
            {
                for (int k = 0; k < length; k++)
                {
                    int idx = horizontal ? line * width + k : k * width + line;
                    prefix[k + 1] = prefix[k] + (src[idx] ? 1 : 0);
                }
                for (int k = 0; k < length; k++)
                {
                    int lo = Math.Max(0, k - radius), hi = Math.Min(length - 1, k + radius);
                    int trues = prefix[hi + 1] - prefix[lo];
                    int idx = horizontal ? line * width + k : k * width + line;
                    dst[idx] = dilate ? trues > 0 : trues == hi - lo + 1;
                }
            }
            return dst;
        }

        /// <summary>8-connected components of mask. labels: component index + 1, 0 = background. Returns the count.</summary>
        public static int Label8(bool[] mask, int width, int height, int[] queueBuffer, out int[] labels)
        {
            labels = new int[mask.Length];
            var queue = queueBuffer ?? new int[mask.Length];
            int count = 0;
            for (int start = 0; start < mask.Length; start++)
            {
                if (!mask[start] || labels[start] != 0)
                    continue;
                count++;
                int head = 0, tail = 0;
                queue[tail++] = start; labels[start] = count;
                while (head < tail)
                {
                    int p = queue[head++];
                    int px = p % width, py = p / width;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int x = px + dx, y = py + dy;
                            if (x < 0 || y < 0 || x >= width || y >= height)
                                continue;
                            int q = y * width + x;
                            if (mask[q] && labels[q] == 0)
                            {
                                labels[q] = count;
                                queue[tail++] = q;
                            }
                        }
                }
            }
            return count;
        }

        // ---------------------------------------------------------------- GPU helpers

        static ComputeShader diffShader;
        static RenderTexture diffTexture;
        static RenderTexture readTexture;
        static Texture2D readBack;

        /// <summary>Tolerant difference (sRGB 0-255, mean over RGB) of two renders of the same size, read back to the CPU.</summary>
        public static float[] ComputeDiff(RenderTexture withDefects, RenderTexture withoutDefects, int toleranceRadius)
        {
            int width = withDefects.width, height = withDefects.height;
            if (diffShader == null)
                diffShader = MyResourceManager.loadComputeShader("DefectVisibilityDiff");
            if (diffTexture == null || diffTexture.width != width || diffTexture.height != height)
            {
                if (diffTexture != null)
                    diffTexture.Release();
                diffTexture = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                diffTexture.enableRandomWrite = true;
                diffTexture.Create();
            }
            int kernel = diffShader.FindKernel("CSMain");
            diffShader.SetTexture(kernel, "RenderWithDefects", withDefects);
            diffShader.SetTexture(kernel, "RenderWithoutDefects", withoutDefects);
            diffShader.SetTexture(kernel, "Diff", diffTexture);
            diffShader.SetInt("radius", Math.Max(0, toleranceRadius));
            diffShader.Dispatch(kernel, (width + 7) / 8, (height + 7) / 8, 1);
            return ReadFloats(diffTexture, -1);
        }

        /// <summary>Single channel float texture (or one slice of a texture array) read back to the CPU.</summary>
        public static float[] ReadFloats(RenderTexture source, int slice)
        {
            int width = source.width, height = source.height;
            if (readTexture == null || readTexture.width != width || readTexture.height != height)
            {
                if (readTexture != null)
                    readTexture.Release();
                readTexture = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
                readTexture.Create();
                readBack = new Texture2D(width, height, TextureFormat.RFloat, false, true);
            }
            if (slice >= 0)
                Graphics.Blit(source, readTexture, slice, 0);
            else
                Graphics.Blit(source, readTexture);
            var previous = RenderTexture.active;
            RenderTexture.active = readTexture;
            readBack.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            readBack.Apply();
            RenderTexture.active = previous;
            return readBack.GetPixelData<float>(0).ToArray();
        }

        /// <summary>Defect mask slice (values = mask value / 255) as bytes.</summary>
        public static byte[] ReadMaskBytes(RenderTexture maskArray, int slice)
        {
            float[] values = ReadFloats(maskArray, slice);
            var bytes = new byte[values.Length];
            for (int i = 0; i < values.Length; i++)
                bytes[i] = (byte)Mathf.Clamp(Mathf.RoundToInt(values[i] * 255.0f), 0, 255);
            return bytes;
        }

        /// <summary>Writes an 8 bit single channel png (rows in texture order, like ImageSaver).</summary>
        public static void SavePng(byte[] pixels, int width, int height, string filenameWithoutExtension)
        {
            var texture = new Texture2D(width, height, TextureFormat.R8, false, true);
            texture.SetPixelData(pixels, 0);
            texture.Apply();
            System.IO.File.WriteAllBytes(filenameWithoutExtension + ".png", texture.EncodeToPNG());
            UnityEngine.Object.Destroy(texture);
        }
    }
}
