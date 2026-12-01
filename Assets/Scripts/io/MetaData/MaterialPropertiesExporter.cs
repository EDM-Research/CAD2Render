using RayFire;
using SimpleJSON;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Assets.Scripts.io.MISC
{
    class MaterialPropertiesExporter : ExportDatasetInterface
    {
        private ImageSaver imageSaverMaterials;
        GameObject generator;

        public override IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            yield return new WaitForEndOfFrame();

            if (generator == null) { generator = GameObject.FindWithTag("Generator"); }

            int textureCounter = 0;
            foreach (MaterialRandomizeHandler handler in generator.GetComponentsInChildren<MaterialRandomizeHandler>())
            {
                int i = 0;
                MaterialTextures textures = handler.getTextures(i);
                if (imageSaverMaterials == null && textures != null) { imageSaverMaterials = new ImageSaver(textures.resolution.x, textures.resolution.y); }
                while (textures != null)
                {
                    ++i;
                    if (!HasParentWithTag(textures.rend.gameObject, "ExportInstanceInfo"))
                    {
                        textures = handler.getTextures(i);
                        continue;
                    }
                    ++textureCounter;

                    switch (textures.material.shader.name)
                    {
                        case "HDRP/Lit":
                            exportLidShader(textures, fileID, textureCounter); break;
                        case "HDRP/LayeredLit":
                            exportLayeredLitShader(textures, fileID, textureCounter); break;
                        default:
                            Debug.LogWarning("Unsuported material export: " + textures.material.shader.name);
                            break;
                    }

                    textures = handler.getTextures(i);
                }
            }
        }

        RenderTexture packedNormalOpenGl = null;
        RenderTexture packedNormalUnity = null;
        ComputeShader normalUnpackShader = null;
        private RenderTexture packNormalToOpenGL(Texture normalMap)
        {
            if(normalMap == null)
                return null;

            if(normalUnpackShader == null)
                normalUnpackShader = MyResourceManager.loadComputeShader("NormalUnpackShader");
            
            if (packedNormalOpenGl == null || normalMap.width!= packedNormalOpenGl.width || normalMap.height != packedNormalOpenGl.height)
            {
                if (packedNormalOpenGl != null)
                {
                    packedNormalOpenGl.Release();
                    packedNormalUnity.Release();
                }
                packedNormalOpenGl = new RenderTexture(normalMap.width, normalMap.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                packedNormalOpenGl.enableRandomWrite = true;
                packedNormalOpenGl.wrapMode = TextureWrapMode.Mirror;
                packedNormalOpenGl.Create();

                packedNormalUnity = new RenderTexture(normalMap.width, normalMap.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                packedNormalUnity.enableRandomWrite = true;
                packedNormalUnity.wrapMode = TextureWrapMode.Mirror;
                packedNormalUnity.Create();
            }
            Graphics.Blit(normalMap, packedNormalUnity);

            int kernelHandle = normalUnpackShader.FindKernel("unpack");

            normalUnpackShader.SetTexture(kernelHandle, "NormalMapIn", packedNormalUnity);
            normalUnpackShader.SetTexture(kernelHandle, "NormalMapOut", packedNormalOpenGl);
            normalUnpackShader.Dispatch(kernelHandle, (packedNormalUnity.width + 7) / 8, (packedNormalUnity.height + 7) / 8, 1);

            return packedNormalOpenGl;
        }

        private void exportLayeredLitShader(MaterialTextures textures, int fileID, int textureCounter)
        {
            var materialparameters = new JSONObject();
            string pathPrefix = getFullPath() + fileID.ToString("D6") + "_" + textureCounter.ToString("D6") + "/";
            ensureDir(pathPrefix);
            ensureDir(pathPrefix + "albedo/");
            ensureDir(pathPrefix + "normal/");
            ensureDir(pathPrefix + "maskMap/");

            for (int layerIndex = 0; layerIndex < textures.GetCurrentLinkedInt("_LayerCount"); ++layerIndex)
            {
                string filename = layerIndex.ToString();

                imageSaverMaterials.Save(textures.GetCurrentLinkedTexture("_BaseColorMap" + layerIndex.ToString()), pathPrefix + "albedo/" + filename, ImageSaver.Extension.png, true);
                imageSaverMaterials.Save(packNormalToOpenGL(textures.GetCurrentLinkedTexture("_NormalMap" + layerIndex.ToString())), pathPrefix + "normal/" + filename, ImageSaver.Extension.png, false);
                imageSaverMaterials.Save(textures.GetCurrentLinkedTexture("_MaskMap" + layerIndex.ToString()), pathPrefix + "maskMap/" + filename, ImageSaver.Extension.png, true);

                materialparameters["_BaseColorMap" + layerIndex.ToString() + "_ST"] = textures.GetCurrentLinkedVector("_BaseColorMap" + layerIndex.ToString() + "_ST");
                materialparameters["_BaseColor" + layerIndex.ToString()] = textures.GetCurrentLinkedVector("_BaseColor" + layerIndex.ToString());
                materialparameters["_Metallic" + layerIndex.ToString()] = textures.GetCurrentLinkedFloat("_Metallic" + layerIndex.ToString());
                materialparameters["_Smoothness" + layerIndex.ToString()] = textures.GetCurrentLinkedFloat("_Smoothness" + layerIndex.ToString());

            }

            imageSaverMaterials.Save(textures.get(MaterialTextures.MapTypes.defectMap), pathPrefix + "defectMask", ImageSaver.Extension.png, true);
            imageSaverMaterials.Save(textures.get(MaterialTextures.MapTypes.layerMask), pathPrefix + "layerMask", ImageSaver.Extension.png, true);
            materialparameters["_LayerMaskMap_ST"] = textures.GetCurrentLinkedVector("_LayerMaskMap_ST");
            System.IO.File.WriteAllText(pathPrefix + "materialProperties.json", materialparameters.ToString());


        }
        private void exportLidShader(MaterialTextures textures, int fileID, int textureCounter)
        {
            imageSaverMaterials.Save(textures.get(MaterialTextures.MapTypes.colorMap), getFullPath() + "albedo/" + fileID.ToString("D6") + "_" + textureCounter.ToString("D6"), ImageSaver.Extension.png, true);
            imageSaverMaterials.Save(packNormalToOpenGL(textures.get(MaterialTextures.MapTypes.normalMap)), getFullPath() + "normal/" + fileID.ToString("D6") + "_" + textureCounter.ToString("D6"), ImageSaver.Extension.png, false);
            imageSaverMaterials.Save(textures.get(MaterialTextures.MapTypes.defectMap), getFullPath() + "defectMask/" + fileID.ToString("D6") + "_" + textureCounter.ToString("D6"), ImageSaver.Extension.png, true);
            imageSaverMaterials.Save(textures.get(MaterialTextures.MapTypes.maskMap), getFullPath() + "maskMap/" + fileID.ToString("D6") + "_" + textureCounter.ToString("D6"), ImageSaver.Extension.png, true);
        }
        protected override void setupCustomPasses(Camera mainCamera){}

        protected override void setupExportPath()
        {
            datasetPrefixPath = "Materials/";
            ensureDir(getFullPath() + "albedo/");
            ensureDir(getFullPath() + "normal/");
            ensureDir(getFullPath() + "defectMask/");
            ensureDir(getFullPath() + "maskMap/");
        }

        // start of a recording: the maps of Lit materials, and the folders <file id>_<material> of LayeredLit materials
        public override IEnumerable<string> existingFiles(int fileID)
        {
            foreach (string folder in new[] { "albedo/", "normal/", "defectMask/", "maskMap/" })
                foreach (string file in numberedFiles(folder, fileID))
                    yield return file;

            foreach (string folder in System.IO.Directory.GetDirectories(getFullPath()))
            {
                var id = System.Text.RegularExpressions.Regex.Match(System.IO.Path.GetFileName(folder), @"^(\d{6,})_\d{6}$");
                if (id.Success && int.Parse(id.Groups[1].Value) >= fileID)
                    foreach (string file in System.IO.Directory.GetFiles(folder, "*", System.IO.SearchOption.AllDirectories))
                        yield return file;
            }
        }

        public static bool HasParentWithTag(GameObject gameObject, string tag)
        {
            Transform current = gameObject.transform;

            while (current != null)
            {
                if (current.CompareTag(tag))
                    return true;

                current = current.parent;
            }

            return false;
        }
    }
}
