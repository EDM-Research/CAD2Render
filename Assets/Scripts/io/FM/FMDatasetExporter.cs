using Assets.Scripts.io.BOP;
using GLTFast;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using static Assets.Scripts.io.FM.FMDataset;

namespace Assets.Scripts.io.FM
{
    public class FMDatasetExporter : ExportDatasetInterface
    {
        private ImageSaver imageSaver;
        public FMExportSettings dataset;
        [InspectorButton("TriggerCloneClicked")]
        public bool clone;
        private void TriggerCloneClicked()
        {
            RandomizerInterface.CloneDataset(ref dataset);
        }

        RenderTexture renderTexture;
        RenderTexture segmentationTexture;
        RenderTexture depthTexture;
        // distance in mm of the value 1.0 in depthTexture (the depth pass can be shared with an exporter that has another max distance)
        private float depthRange;

        public override IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            yield return new WaitForEndOfFrame(); 
            if (imageSaver == null) { imageSaver = new ImageSaver(camera.targetTexture.width, camera.targetTexture.height); }

            if (dataset.exportRender)
                exportRenderTexture(renderTexture, fileID);
            if (dataset.exportSegmentationMasks)
                exportSegmentationTexture(segmentationTexture, fileID);
            if (dataset.exportDepth)
                exportDepthTexture(depthTexture, fileID);

            if (dataset.exportCameraData)
                exportCameraData(camera, fileID);
            if (dataset.exportWorldposition)
                exportObjectData(instantiated_models, camera, fileID);
            if (dataset.exportColors)
                exportObjectColors(instantiated_models);
        }

        protected override void setupExportPath()
        {
            datasetPrefixPath = "fm/";
            ensureDir(getFullPath());
            if (dataset.exportRender)
                ensureDir(getFullPath() + "images/");
            if (dataset.exportSegmentationMasks)
                ensureDir(getFullPath() + "segmentation/");
            if (dataset.exportDepth)
                ensureDir(getFullPath() + "depth/");
        }

        // ---- start of a recording
        public override IEnumerable<string> existingFiles(int fileID)
        {
            return new[] { "images/", "segmentation/", "depth/" }.SelectMany(folder => numberedFiles(folder, fileID));
        }

        public override void clear()
        {
            base.clear();
            foreach (string file in new[] { "annotations.txt", "colors.json", "camera.txt" })
                File.Delete(getFullPath() + file);
        }

        public override void resume(int fileID)
        {
            base.resume(fileID);
            string annotations = getFullPath() + "annotations.txt"; // one line of json per image
            if (File.Exists(annotations))
                File.WriteAllLines(annotations, File.ReadAllLines(annotations).Where(line =>
                {
                    Match id = Regex.Match(line, @"^\{""id"":(\d+)");
                    return !id.Success || int.Parse(id.Groups[1].Value) < fileID;
                }).ToArray());
        }

        protected override void setupCustomPasses(Camera mainCamera)
        {
            DrawSegmentationObjectsCustomPass segmentationMaskRenderer = (DrawSegmentationObjectsCustomPass)customPassVolume.customPasses.Find(pass => pass.name == "SegmentationPass");
            if (segmentationMaskRenderer == null)
            {
                segmentationTexture = new RenderTexture(mainCamera.targetTexture.width, mainCamera.targetTexture.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                segmentationMaskRenderer = new DrawSegmentationObjectsCustomPass(segmentationTexture);
                segmentationMaskRenderer.name = "SegmentationPass";
                customPassVolume.customPasses.Add(segmentationMaskRenderer);
            }
            segmentationMaskRenderer.enabled = true;
            segmentationTexture = segmentationMaskRenderer.targetTexture;

            CustomShaderRenderToTexturePass DepthRenderer = (CustomShaderRenderToTexturePass)customPassVolume.customPasses.Find(pass => pass.name == "DepthPass");
            if(DepthRenderer == null)
            {
                depthTexture = new RenderTexture(mainCamera.targetTexture.width, mainCamera.targetTexture.height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
                depthTexture.enableRandomWrite = true;
                depthTexture.Create();

                var depthMat = new Material(Shader.Find("Unlit/Depth"));
                depthMat.SetFloat("_DepthMaxDistance", GeometryUtils.convertMmToUnity(Math.Max(dataset.maxDepthDistance, 1.0f)));

                DepthRenderer = new CustomShaderRenderToTexturePass(depthMat, Color.black, depthTexture);
                DepthRenderer.name = "DepthPass";
                customPassVolume.customPasses.Add(DepthRenderer);
            }
            else
            {
                if (DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance") != GeometryUtils.convertMmToUnity(dataset.maxDepthDistance))
                    Debug.LogWarning("Max depth distance for depth renderer is different between exporters. " + DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance").ToString() + " is used.");
            }
            DepthRenderer.enabled = true;
            DepthRenderer.layerCamera = mainCamera; // the depth of what the image shows
            depthTexture = DepthRenderer.targetTexture;
            depthRange = GeometryUtils.convertUnityToMm(DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance"));

            renderTexture = mainCamera.targetTexture;
        }
        public override List<(string, RenderTexture)> getTextureOutputs()
        {
            var list = new List<(string, RenderTexture)>();
            list.Add((datasetPrefixPath + "Main", renderTexture));
            list.Add((datasetPrefixPath + "Segmentation", segmentationTexture));
            if (dataset.exportDepth)
                list.Add((datasetPrefixPath + "Depth", depthTexture));

            return list;
        }

        private void exportDepthTexture(RenderTexture depthTexture, int fileID)
        {
            imageSaver.Save(depthTexture, getFullPath() + "depth/" + fileID + "_depth", dataset.depthMapExt, false, true);
        }


        private void exportObjectData(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            StreamWriter writer = new StreamWriter(getFullPath() + "annotations.txt", true);

            FMDataset.SaveObject AnnotationData = new FMDataset.SaveObject();
            AnnotationData.id = fileID;
            AnnotationData.proj = new float[16] { camera.projectionMatrix[0,0], camera.projectionMatrix[1, 0], camera.projectionMatrix[2, 0], camera.projectionMatrix[3, 0],
                                                  camera.projectionMatrix[0,1], camera.projectionMatrix[1, 1], camera.projectionMatrix[2, 1], camera.projectionMatrix[3, 1],
                                                  camera.projectionMatrix[0,2], camera.projectionMatrix[1, 2], camera.projectionMatrix[2, 2], camera.projectionMatrix[3, 2],
                                                  camera.projectionMatrix[0,3], camera.projectionMatrix[1, 3], camera.projectionMatrix[2, 3], camera.projectionMatrix[3, 3]};

            AnnotationData.worldToCam = new float[16] { camera.transform.worldToLocalMatrix[0,0], camera.transform.worldToLocalMatrix[1, 0], camera.transform.worldToLocalMatrix[2, 0], camera.transform.worldToLocalMatrix[3, 0],
                                                        camera.transform.worldToLocalMatrix[0,1], camera.transform.worldToLocalMatrix[1, 1], camera.transform.worldToLocalMatrix[2, 1], camera.transform.worldToLocalMatrix[3, 1],
                                                        camera.transform.worldToLocalMatrix[0,2], camera.transform.worldToLocalMatrix[1, 2], camera.transform.worldToLocalMatrix[2, 2], camera.transform.worldToLocalMatrix[3, 2],
                                                        camera.transform.worldToLocalMatrix[0,3], camera.transform.worldToLocalMatrix[1, 3], camera.transform.worldToLocalMatrix[2, 3], camera.transform.worldToLocalMatrix[3, 3]};
            
            AnnotationData.models = new List<SaveModel>();
            Texture2D depthValues = dataset.exportImagePosition ? readDepthTexture() : null;
            for (int i = 0; i < instantiated_models.Count; ++i)
            {
                GameObject model = instantiated_models[i];

                Transform[] allChildren = model.GetComponentsInChildren<Transform>();
                foreach (Transform child in allChildren)
                {
                    if ((child == model.transform) || //always export the base model
                        (dataset.exportSubModels) ||
                        (dataset.exportKeypoints && child.tag == "Keypoint"))
                    {
                        SaveModel saveModel = new SaveModel();
                        saveModel.instance = i;
                        saveModel.name = child.name;
                        if (dataset.exportWorldposition)
                            saveModel = addWorldPositionToSaveModel(saveModel, child);
                        if (dataset.exportImagePosition)
                            saveModel = addImagePositionToSaveModel(saveModel, child, camera, depthValues);

                        AnnotationData.models.Add(saveModel);
                    }
                }
            }

            if (depthValues != null)
                UnityEngine.Object.Destroy(depthValues);

            string json = JsonUtility.ToJson(AnnotationData);

            writer.WriteLine(json);
            writer.Flush();
            writer.Close();

        }

        private SaveModel addWorldPositionToSaveModel(SaveModel saveModel, Transform model)
        {
            // Save column first
            saveModel.locToWorld = new float[16] {model.transform.localToWorldMatrix[0,0], model.transform.localToWorldMatrix[1, 0], model.transform.localToWorldMatrix[2, 0], model.transform.localToWorldMatrix[3, 0],
                                                  model.transform.localToWorldMatrix[0,1], model.transform.localToWorldMatrix[1, 1], model.transform.localToWorldMatrix[2, 1], model.transform.localToWorldMatrix[3, 1],
                                                  model.transform.localToWorldMatrix[0,2], model.transform.localToWorldMatrix[1, 2], model.transform.localToWorldMatrix[2, 2], model.transform.localToWorldMatrix[3, 2],
                                                  model.transform.localToWorldMatrix[0,3], model.transform.localToWorldMatrix[1, 3], model.transform.localToWorldMatrix[2, 3], model.transform.localToWorldMatrix[3, 3]};

            return saveModel;
        }
        // the depth as float (linear), an 8 bit copy is too coarse for the error margin of the visibility check
        private Texture2D readDepthTexture()
        {
            RenderTexture currentActiveRT = RenderTexture.active;
            RenderTexture.active = depthTexture;
            Texture2D depthValues = new Texture2D(depthTexture.width, depthTexture.height, TextureFormat.RGBAFloat, false, true);
            depthValues.ReadPixels(new Rect(0, 0, depthTexture.width, depthTexture.height), 0, 0);
            RenderTexture.active = currentActiveRT;
            return depthValues;
        }

        private SaveModel addImagePositionToSaveModel(SaveModel saveModel, Transform model, Camera camera, Texture2D depthValues)
        {
            Vector3 screenPos = camera.WorldToScreenPoint(model.position);
            saveModel.imgPos = new float[2] { screenPos.x, screenPos.y };
            saveModel.occluded = false;

            if (screenPos.x >= 0 && screenPos.x < depthTexture.width &&
                screenPos.y >= 0 && screenPos.y < depthTexture.height)
            {
                var depthDistance = GeometryUtils.convertMmToUnity(depthValues.GetPixel((int)screenPos.x, (int)screenPos.y).r * depthRange);
                float delta = GeometryUtils.convertMmToUnity(0.5f);//use 0.5mm of error margin on visibility check with the depth test
                // screenPos.z is the distance along the view direction, like the depth texture
                // depth 0: nothing is drawn there, so nothing is in front of it
                saveModel.occluded = (depthDistance > 0 && screenPos.z - depthDistance > delta) || screenPos.z < 0;
            }
            else
                saveModel.occluded = true;

            return saveModel;
        }

        private void exportCameraData(Camera camera, int fileID)
        {
            Matrix4x4 intrinsics = GeometryUtils.getIntrinsicsMatrix(camera, camera.targetTexture.width, camera.targetTexture.height);

            StreamWriter writer = new StreamWriter(getFullPath() + "camera.txt", false);
            writer.WriteLine(intrinsics[0, 0] + ", 0, " + intrinsics[0, 2]);
            writer.WriteLine("0, " + intrinsics[1, 1] + ", " + intrinsics[1, 2]);
            writer.WriteLine("0, 0, 1");

            writer.Flush();
            writer.Close();
        }

        private void exportSegmentationTexture(RenderTexture segmentationTexture, int fileID)
        {
            imageSaver.Save(segmentationTexture, getFullPath() + "segmentation/" + fileID + "_seg", dataset.outputExt, false);
        }

        private void exportRenderTexture(RenderTexture renderTexture, int fileID)
        {
            imageSaver.Save(renderTexture, getFullPath() + "images/" + fileID + "_img", dataset.outputExt, true);
        }

        public void exportObjectColors(List<GameObject> instantiatedModels)
        {
            StreamWriter writer = new StreamWriter(getFullPath() + "colors.json", true);

            FMDataset.ModelColors modelColors = new FMDataset.ModelColors();
            modelColors.modelColors = new List<ModelColor>();
            for (int index = 0; index < instantiatedModels.Count; ++index)
            {
                UnityEngine.GameObject model = instantiatedModels[index];

                if (dataset.exportSubModels)
                {
                    int subModelIdx = 0;
                    foreach (Transform child in model.transform)
                    {
                        Color color = ColorEncoding.GetColorByIndex(subModelIdx);
                        Color32 writeColor = color;
                        ModelColor modelColor = new ModelColor(child.name, writeColor.r, writeColor.g, writeColor.b);
                        modelColors.modelColors.Add(modelColor);
                        subModelIdx += 1;
                    }
                }
                else
                {
                    Color color = ColorEncoding.GetColorByIndex(index);
                    Color32 writeColor = color;
                    ModelColor modelColor = new ModelColor(model.name, writeColor.r, writeColor.g, writeColor.b);
                    modelColors.modelColors.Add(modelColor);
                }
            }
            string json = JsonUtility.ToJson(modelColors);
            writer.WriteLine(json);

            writer.Close();
        }
    }
}