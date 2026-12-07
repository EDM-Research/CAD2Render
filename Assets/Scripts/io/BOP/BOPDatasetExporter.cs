using SimpleJSON;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using static Assets.Scripts.io.BOP.BOPDataset;

namespace Assets.Scripts.io.BOP
{
    [System.Serializable]
    public class BOPDatasetExporter : ExportDatasetInterface
    {
        protected ImageSaver imageSaver;

        public BOPExportSettings dataset;
        [InspectorButton("TriggerCloneClicked")]
        public bool clone;
        private void TriggerCloneClicked()
        {
            RandomizerInterface.CloneDataset(ref dataset);
        }

        protected RenderTexture renderTexture;
        protected RenderTexture segmentationTexture;
        protected RenderTexture segmentationTextureArray;
        protected RenderTexture depthTexture; 
        // distance in mm of the value 1.0 in depthTexture (the depth pass can be shared with an exporter that has another max distance)
        protected float depthRange;

        public override IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            yield return new WaitForEndOfFrame();
            imageSaver = ImageSaver.Get(renderTexture); // shared saver of this size
            fileID += 1;//bop starts indexing from 1

            if (dataset.exportRender)
                exportRenderTexture(fileID);
            if (dataset.exportSegmentationMasks)
            {
                exportSegmentationTexture(instantiated_models, fileID);
                exportDefectTypes();
            }
            if (dataset.exportCameraData)
                exportCameraData(camera, fileID);
            if (dataset.exportObjectData)
                exportObjectData(instantiated_models, camera, fileID);
            if (dataset.exportKeypoints)
                exportKeyPoints(instantiated_models, camera, fileID);
            if (dataset.exportDepth)
                exportDepthTexture(fileID);
        }
        protected override void setupExportPath()
        {
            datasetPrefixPath = "bop/train_PBR/";
            ensureDir(getFullPath());

            ensureDir(getFullPath()+ "rgb/");
            ensureDir(getFullPath()+ "mask/");
            ensureDir(getFullPath()+ "mask_visib/");
                                  
            ensureDir(getFullPath()+ "mask_defect/");
            ensureDir(getFullPath()+ "mask_defect_visib/");
                                  
            ensureDir(getFullPath()+ "depth/");
        }

        // ---- start of a recording (file names and json keys start at 1: fileID + 1)
        protected virtual IEnumerable<string> imageFolders()
        {
            return new[] { "rgb/", "rgb_without_defects/", "mask/", "mask_visib/", "mask_defect/", "mask_defect_visib/", "depth/" };
        }
        // files with one entry per image
        private static readonly string[] imageJSONs = { "scene_camera.json", "scene_gt.json", "keyPoints_gt.json", "scene_defect_visibility.json" };

        public override IEnumerable<string> existingFiles(int fileID)
        {
            return imageFolders().SelectMany(folder => numberedFiles(folder, fileID + 1));
        }

        public override void clear()
        {
            base.clear();
            foreach (string json in imageJSONs.Concat(new[] { "model_id.json", "defect_types.json" }))
                File.Delete(getFullPath() + json);
            modelIdsWrittenPerFolder.Remove(getFullPath());
        }

        public override void resume(int fileID)
        {
            base.resume(fileID);
            foreach (string json in imageJSONs)
                trimJSON(getFullPath() + json, fileID + 1);
            restoreModelIds();
            restoreDefectTypes();
        }

        // continue with the model ids of the earlier run
        private void restoreModelIds()
        {
            if (!File.Exists(getFullPath() + "model_id.json"))
                return;
            obj_name_to_id.Clear();
            var written = new HashSet<string>();
            foreach (var entry in JSON.Parse(File.ReadAllText(getFullPath() + "model_id.json")))
            {
                int id = Int32.Parse(entry.Key);
                obj_name_to_id[entry.Value.Value] = new idExportPair { id = id, exported = File.Exists(getModelFile(id)) };
                written.Add(entry.Value.Value);
            }
            modelIdsWrittenPerFolder[getFullPath()] = written;
        }

        // continue with the defect type ids of the earlier run. They were already registered when the scene started, the
        // defects get their restored id with the randomization of the first image.
        private void restoreDefectTypes()
        {
            if (!File.Exists(getFullPath() + "defect_types.json"))
                return;
            FalseColor.ClearDefectTypes();
            foreach (var entry in JSON.Parse(File.ReadAllText(getFullPath() + "defect_types.json")))
                FalseColor.RegisterDefectType(entry.Value.Value, Int32.Parse(entry.Key));
        }

        // bop/train_PBR/<scene>/ -> bop/models/
        private string getModelFile(int id)
        {
            return Path.GetFullPath(getFullPath() + "../../models/") + String.Format("obj_{0:000000}.ply", id);
        }

        public override void onRenderStart(Camera camera, int fileID)
        {
            var exportObjects = MainRandomizer.ExportObjects(); // the same order as the export at the end of the render
            int count = exportObjects.Count;
            setExportIndices(exportObjects);

            if(count > dataset.maxSegmentationObjects || count == 0)
            {
                segmentationMaskRenderer.targetTextureArray = null;
                segmentationMaskRenderer.restartCycle(0);
                return;
            }
            checkRenderFrames(count);
            if (segmentationTextureArray != null && segmentationTextureArray.volumeDepth < count)
            {
                segmentationTextureArray.Release();
                segmentationTextureArray = null;
            }
            if (segmentationTextureArray == null)
            {
                segmentationTextureArray = new RenderTexture(segmentationTexture.width, segmentationTexture.height, 24);
                segmentationTextureArray.dimension = TextureDimension.Tex2DArray;
                segmentationTextureArray.volumeDepth = count;
                segmentationTextureArray.enableRandomWrite = true;
                segmentationTextureArray.Create();
            }

            segmentationMaskRenderer.targetTextureArray = segmentationTextureArray;
            segmentationMaskRenderer.restartCycle(count);
        }

        // Slice i of the mask array is the i-th export object: give every object its position in the list (false color ids can
        // have gaps or be missing), and put it in the property blocks that are already set (they are set again with the defects).
        private static MaterialPropertyBlock exportIndexBlock; // made on first use: not allowed while Unity creates the component
        private static void setExportIndices(List<GameObject> exportObjects)
        {
            if (exportIndexBlock == null)
                exportIndexBlock = new MaterialPropertyBlock();
            foreach (var falseColor in UnityEngine.Object.FindObjectsByType<FalseColor>(FindObjectsSortMode.None))
                falseColor.exportIndex = -1;
            for (int i = 0; i < exportObjects.Count; ++i)
                foreach (var falseColor in exportObjects[i].GetComponentsInChildren<FalseColor>()) // incl. those of missing parts
                    falseColor.exportIndex = i;

            foreach (var rend in UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                var falseColor = rend.GetComponentInParent<FalseColor>();
                for (int slot = 0; slot < rend.sharedMaterials.Length; ++slot)
                {
                    rend.GetPropertyBlock(exportIndexBlock, slot);
                    if (exportIndexBlock.HasFloat("_objectId") || exportIndexBlock.HasInt("_objectId"))
                    {
                        exportIndexBlock.SetInt("_objectId", falseColor != null ? falseColor.exportIndex : -1);
                        rend.SetPropertyBlock(exportIndexBlock, slot);
                    }
                }
            }
        }

        // One mask per frame: after the defects are added (numRenderFrames + 1 frames) the full mask and one mask per object
        // must be rendered again, otherwise mask/ and mask_defect/ contain masks of an earlier image.
        private int maxCheckedObjects = 0;
        private void checkRenderFrames(int count)
        {
            var mainExporter = GetComponentInParent<MainExporter>();
            if (count <= maxCheckedObjects || mainExporter == null || mainExporter.dataset == null)
                return;
            maxCheckedObjects = count;
            if (mainExporter.dataset.numRenderFrames < count)
                Debug.LogError($"BOP export: {count} objects need at least {count} render frames (Num Render Frames is {mainExporter.dataset.numRenderFrames}). " +
                    "Some masks in mask/ and mask_defect/ are from an earlier image.", this);
        }

        private DrawSegmentationObjectsCustomPass segmentationMaskRenderer;
        protected override void setupCustomPasses(Camera mainCamera)
        {
            segmentationMaskRenderer = (DrawSegmentationObjectsCustomPass)customPassVolume.customPasses.Find(pass => pass.name == "SegmentationPass");
            if (segmentationMaskRenderer == null)
            {
                segmentationTexture = new RenderTexture(mainCamera.targetTexture.width, mainCamera.targetTexture.height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                segmentationTexture.Create();
                segmentationMaskRenderer = new DrawSegmentationObjectsCustomPass(segmentationTexture);
                segmentationMaskRenderer.name = "SegmentationPass";
                customPassVolume.customPasses.Add(segmentationMaskRenderer);
            }
            segmentationMaskRenderer.enabled = true;
            segmentationTexture = segmentationMaskRenderer.targetTexture;
            
            CustomShaderRenderToTexturePass DepthRenderer = (CustomShaderRenderToTexturePass)customPassVolume.customPasses.Find(pass => pass.name == "DepthPass");
            if (DepthRenderer == null)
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
                if (DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance") != GeometryUtils.convertMmToUnity(Math.Max(dataset.maxDepthDistance, 1.0f)))
                    Debug.LogWarning("Max depth distance for depth renderer is different between exporters. " + DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance").ToString() + " is used.");
            }
            DepthRenderer.enabled = true;
            DepthRenderer.layerCamera = mainCamera; // the depth of what the image shows
            depthTexture = DepthRenderer.targetTexture;
            depthRange = GeometryUtils.convertUnityToMm(DepthRenderer.overrideMaterial.GetFloat("_DepthMaxDistance"));
            if (dataset.exportDepth && dataset.depthMapExt == ImageSaver.Extension.jpg)
                Debug.LogWarning("BOP export: depth maps in jpg are lossy and only 8 bit, use png (16 bit) or exr (float) for accurate depth.");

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

        struct idExportPair { public int id; public bool exported; }
        // obj_id per model name. Kept over all scene folders of a recording, restored from model_id.json when resuming.
        private static Dictionary<string, idExportPair> obj_name_to_id = new Dictionary<string, idExportPair>();
        private static readonly Regex bopModelName = new Regex(@"^obj_(\d{6})$");

        // Fixed ids for all models the randomizers can spawn, so an id does not depend on the (random) order in which the
        // models first appear: models named like obj_000004 keep their number, the others are numbered in name order after
        // the highest id in use. Models that already have an id (earlier scene folder, or restored when resuming) keep it.
        public override void registerExportModels(IEnumerable<string> modelNames)
        {
            var newNames = modelNames.Where(name => !string.IsNullOrEmpty(name) && !obj_name_to_id.ContainsKey(name)).Distinct().ToList();
            foreach (string name in newNames)
                if (tryGetBopId(name, out int bopId))
                    assignId(name, bopId);

            int nextId = obj_name_to_id.Values.Select(pair => pair.id).DefaultIfEmpty(0).Max() + 1;
            foreach (string name in newNames.Where(name => !obj_name_to_id.ContainsKey(name)).OrderBy(name => name, StringComparer.Ordinal))
                assignId(name, nextId++);
        }

        static private idExportPair getExportIdOfModel(GameObject model)
        {
            // Models that were not registered at the start (registerExportModels), e.g. scene objects that are tagged for
            // export during the randomization: their id follows the order in which they appear.
            if (obj_name_to_id.ContainsKey(model.name) == false)
            {
                if (tryGetBopId(model.name, out int bopId))
                    assignId(model.name, bopId);
                else
                {
                    int id = 1;
                    while (obj_name_to_id.Values.Any(pair => pair.id == id))
                        ++id;
                    assignId(model.name, id);
                }
            }
            return obj_name_to_id[model.name];
        }

        // id of a model named in the BOP style (obj_000004 -> 4)
        static private bool tryGetBopId(string modelName, out int id)
        {
            Match match = bopModelName.Match(modelName);
            id = match.Success ? Int32.Parse(match.Groups[1].Value) : 0;
            return match.Success;
        }

        static private void assignId(string modelName, int id)
        {
            foreach (var entry in obj_name_to_id)
                if (entry.Value.id == id && entry.Key != modelName)
                    Debug.LogWarning($"BOP export: models '{entry.Key}' and '{modelName}' both get obj_id {id}. A model named obj_{id:D6} appeared after another model got that id. Register all models up front or rename them.");
            obj_name_to_id[modelName] = new idExportPair { id = id, exported = false };
        }

        public void exportRenderTexture(int fileID)
        {
            imageSaver.Save(renderTexture, getFullPath()+ "rgb/" + fileID.ToString("D6"), dataset.outputExt, true);
        }

        public override IEnumerator exportFrameWithoutDefects(Camera camera, int fileID)
        {
            yield return new WaitForEndOfFrame();
            imageSaver = ImageSaver.Get(renderTexture);
            fileID += 1;//bop starts indexing from 1

            if (dataset.exportRender && dataset.exportRenderWithoutDefects)
            {
                ensureDir(getFullPath() + "rgb_without_defects/");
                imageSaver.Save(renderTexture, getFullPath() + "rgb_without_defects/" + fileID.ToString("D6"), dataset.outputExt, true);
            }

            // keep the render without defects to judge the visibility of the defects in the render with defects
            if (dataset.exportSegmentationMasks)
            {
                if (renderWithoutDefects == null || renderWithoutDefects.width != renderTexture.width || renderWithoutDefects.height != renderTexture.height)
                {
                    if (renderWithoutDefects != null)
                        renderWithoutDefects.Release();
                    var descriptor = renderTexture.descriptor;
                    descriptor.depthBufferBits = 0;
                    descriptor.msaaSamples = 1;
                    descriptor.enableRandomWrite = false;
                    renderWithoutDefects = new RenderTexture(descriptor);
                    renderWithoutDefects.Create();
                }
                Graphics.Blit(renderTexture, renderWithoutDefects);
                renderWithoutDefectsFileID = fileID;
            }
        }
        public void exportDepthTexture(int fileID)
        {
            imageSaver.Save(depthTexture, getFullPath()+ "depth/" + fileID.ToString("D6"), dataset.depthMapExt, false, true);
        }

        // Table of the values in mask_defect / mask_defect_visib: defect type id -> name of the defect data asset.
        // Rewritten every frame so it contains every type registered so far (see FalseColor.RegisterDefectType).
        private void exportDefectTypes()
        {
            var json = new JSONObject();
            foreach (var defectType in FalseColor.GetDefectTypes())
                json[defectType.Key.ToString()] = defectType.Value;
            File.WriteAllText(getFullPath() + "defect_types.json", json.ToString(4));
        }

        // ---- defect visibility (see DefectVisibility.cs)
        private RenderTexture renderWithoutDefects;      // copy of the render without defects of renderWithoutDefectsFileID
        private int renderWithoutDefectsFileID = -1;

        /// <summary>
        /// Saves mask_defect and mask_defect_visib (8 bit png) with the visible flag (64) cleared on the defects that do not
        /// change the render. Returns false (nothing saved) when there is no render without defects of this image.
        /// </summary>
        private bool exportDefectMasksWithVisibility(int objectCount, int fileID)
        {
            if (renderWithoutDefects == null || renderWithoutDefectsFileID != fileID)
                return false; // no render without defects of this image (no split defect rendering): exported as visible
            int width = splitSegmentationDefectTextures.width, height = splitSegmentationDefectTextures.height;
            if (renderTexture.width != width || renderTexture.height != height)
            {
                Debug.LogWarning("BOP export: render and segmentation size differ, defect visibility skipped.");
                return false;
            }

            var settings = new DefectVisibility.Settings
            {
                toleranceRadius = dataset.visibilityShiftTolerance,
                pixelThreshold = dataset.visibilityPixelThreshold,
                scoreThreshold = dataset.visibilityScoreThreshold,
                scoreCap = dataset.visibilityScoreCap,
                groupDilate = dataset.visibilityGroupDilate,
                diffErode = dataset.visibilityDiffErode,
            };
            float[] diff = DefectVisibility.ComputeDiff(renderTexture, renderWithoutDefects, settings.toleranceRadius);

            var imageScores = new JSONArray();
            for (int i = 0; i < objectCount; i++)
            {
                byte[] defect = DefectVisibility.ReadMaskBytes(splitSegmentationDefectTextures, i);
                byte[] defectVisib = DefectVisibility.ReadMaskBytes(splitSegmentationDefectVisibTextures, i);
                var groups = DefectVisibility.FindDefectGroups(defect, diff, width, height, settings, out int[] labels);
                DefectVisibility.ApplyVisibility(defect, labels, groups);
                DefectVisibility.ApplyVisibility(defectVisib, labels, groups);

                string suffix = fileID.ToString("D6") + "_" + (i + 1).ToString("D6");
                DefectVisibility.SavePng(defect, width, height, getFullPath() + "mask_defect/" + suffix);
                DefectVisibility.SavePng(defectVisib, width, height, getFullPath() + "mask_defect_visib/" + suffix);

                foreach (var group in groups)
                {
                    var entry = new JSONObject();
                    entry["gt_id"] = i;
                    entry["x"] = group.centerX;
                    entry["y"] = height - 1 - group.centerY; // image coordinates (y down)
                    entry["score"] = group.score;
                    entry["peak_diff"] = group.peak;
                    entry["blob_px"] = group.blobPixels;
                    entry["visible"] = group.visible;
                    imageScores.Add(entry);
                }
            }
            if (dataset.exportDefectVisibilityScores)
            {
                var json = new JSONObject();
                json[fileID.ToString()] = imageScores;
                appendToJSON(getFullPath() + "scene_defect_visibility.json", json.ToString());
            }
            return true;
        }

        RenderTexture splitSegmentationTextures;
        RenderTexture splitSegmentationDefectTextures;
        RenderTexture splitSegmentationDefectVisibTextures;
        private void ensureSplitTextureStack(ref RenderTexture saveLocation, int stackSize, int width, int height)
        {
            //create a texture array to generate the segmenation image for each object
            if (saveLocation == null || saveLocation.volumeDepth < stackSize)
            {
                if (saveLocation != null)
                {
                    saveLocation.Release();
                }
                saveLocation = new RenderTexture(width, height, 0, RenderTextureFormat.RFloat);
                saveLocation.dimension = UnityEngine.Rendering.TextureDimension.Tex2DArray;
                saveLocation.volumeDepth = stackSize;
                saveLocation.enableRandomWrite = true;
                saveLocation.Create();
            }
        }
        public void exportSegmentationTexture(List<UnityEngine.GameObject> instantiated_models, int fileID)
        {
            if (instantiated_models.Count == 0)
            {
                Debug.LogWarning("No objects are exported. Check the export settings of the main generator and the object spawners");
                return;
            }
            if (instantiated_models.Count > dataset.maxSegmentationObjects)
            {
                imageSaver.Save(segmentationTexture, getFullPath()+ "mask_visib/" + fileID.ToString("D6"), dataset.outputExt, false, false);
                return;
            }

            ensureSplitTextureStack(ref splitSegmentationTextures, instantiated_models.Count, segmentationTexture.width, segmentationTexture.height);
            ensureSplitTextureStack(ref splitSegmentationDefectTextures, instantiated_models.Count, segmentationTexture.width, segmentationTexture.height);
            ensureSplitTextureStack(ref splitSegmentationDefectVisibTextures, instantiated_models.Count, segmentationTexture.width, segmentationTexture.height);

            //save the false collors of each object in an array (raw, like the segmentation texture: see FalseColor.ApplyFalseColorProperties)
            Vector3[] colorData = new Vector3[instantiated_models.Count];
            int i = 0;
            foreach (GameObject instance in instantiated_models)
            {
                var temp = instance.GetComponent<FalseColor>();
                if (temp != null)
                    colorData[i] = new Vector3(temp.falseColor.r, temp.falseColor.g, temp.falseColor.b);
                else
                {
                    Debug.LogError("No false color attached to export object: " + instance.name);
                    colorData[i] = new Vector3(0, 0, 0);
                }
                ++i;
            }

            ComputeShader SegmentationShader = MyResourceManager.loadComputeShader("VisualMaskShader");
            int kernelHandle = SegmentationShader.FindKernel("CSMain");
            //upload the collor array to the gpu
            ComputeBuffer ColorBuffer = new ComputeBuffer(colorData.Length, sizeof(float) * 3);
            ColorBuffer.SetData(colorData);
            SegmentationShader.SetBuffer(kernelHandle, "FalseColors", ColorBuffer);

            //link the input and output texture for the visual mask shader
            SegmentationShader.SetTexture(kernelHandle, "segmentationTexture", segmentationTexture);
            SegmentationShader.SetTexture(kernelHandle, "ResultSegmentation", splitSegmentationTextures);
            SegmentationShader.SetTexture(kernelHandle, "ResultDefectVisib", splitSegmentationDefectVisibTextures);

            SegmentationShader.SetTexture(kernelHandle, "segmentationTextureArray", segmentationTextureArray);
            SegmentationShader.SetTexture(kernelHandle, "ResultDefect", splitSegmentationDefectTextures);

            //split the segmentation textures
            SegmentationShader.Dispatch(kernelHandle, (segmentationTexture.width + 7) / 8, (segmentationTexture.height + 7) / 8, instantiated_models.Count);
            ColorBuffer.Dispose();//clean disposel of the collor buffer (might want to edit this so the buffer is reused)

            imageSaver.SaveArray(splitSegmentationTextures, instantiated_models.Count, getFullPath()+ "mask_visib/" + fileID.ToString("D6"), dataset.outputExt, false, true);
            // defect masks are 8 bit: 0 = no defect, 255 - defect type id (see defect_types.json; 255 = unknown type)
            if (!exportDefectMasksWithVisibility(instantiated_models.Count, fileID))
            {
                imageSaver.SaveArray(splitSegmentationDefectVisibTextures, instantiated_models.Count, getFullPath()+ "mask_defect_visib/" + fileID.ToString("D6"), dataset.outputExt, false, true, true);
                imageSaver.SaveArray(splitSegmentationDefectTextures, instantiated_models.Count, getFullPath()+ "mask_defect/"  + fileID.ToString("D6"), dataset.outputExt, false, true, true);
            }
            imageSaver.SaveArray(segmentationTextureArray, instantiated_models.Count, getFullPath()+ "mask/" + fileID.ToString("D6"), dataset.outputExt, false, true);
        }


        // pixel value of the max depth in an exported depth map. BOP: depth in mm = pixel value * depth_scale
        private static float getDepthPixelMax(ImageSaver.Extension extension)
        {
            switch (extension)
            {
                case ImageSaver.Extension.png: return 65535.0f; // 16 bit
                case ImageSaver.Extension.jpg: return 255.0f;   // 8 bit
                default: return 1.0f;                           // exr: float, 0-1
            }
        }

        public void exportCameraData(Camera camera, int fileID)
        {
            UnityEngine.Matrix4x4 camToWorld = ConvertUnityToOpenCV(camera.transform.rotation, camera.transform.position);
            UnityEngine.Matrix4x4 worldToCam = camToWorld.inverse;
            // exporting scene camera metadata
            CameraListObject scene_camera_obj = new BOPDataset.CameraListObject();
            scene_camera_obj.camera_gt = new Dictionary<string, CameraObject>();

            CameraObject camera_gt = new CameraObject();
            camera_gt.cam_K = new Matrix3x3Object();
            camera_gt.cam_K.mat = GeometryUtils.getIntrinsicsMatrix(camera, renderTexture.width, renderTexture.height);
            camera_gt.cam_R_w2c = new Matrix3x3Object();
            camera_gt.cam_R_w2c.mat = worldToCam;
            camera_gt.cam_t_w2c = new VectorObject();
            camera_gt.cam_t_w2c.vector = GeometryUtils.convertUnityToMm(new UnityEngine.Vector3(worldToCam[0, 3], worldToCam[1, 3], worldToCam[2, 3]));
            camera_gt.cam_R_c2w = new Matrix3x3Object();
            camera_gt.cam_R_c2w.mat = camToWorld;
            camera_gt.cam_t_c2w = new VectorObject();
            camera_gt.cam_t_c2w.vector = GeometryUtils.convertUnityToMm(new UnityEngine.Vector3(camToWorld[0, 3], camToWorld[1, 3], camToWorld[2, 3]));
            camera_gt.depth_scale = depthRange / getDepthPixelMax(dataset.depthMapExt);

            scene_camera_obj.camera_gt[fileID.ToString()] = camera_gt;
            string text_scene_camera = scene_camera_obj.Serialize().ToString();
            appendToJSON(getFullPath()+"scene_camera.json", text_scene_camera);
        }

        public void exportKeyPoints(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            RenderTexture currentActiveRT = RenderTexture.active;
            RenderTexture.active = depthTexture;
            Texture2D depthText = new Texture2D(depthTexture.width, depthTexture.height, TextureFormat.RGBAFloat, false, true); // 8 bit is too coarse
            depthText.ReadPixels(new Rect(0, 0, depthTexture.width, depthTexture.height), 0, 0);
            RenderTexture.active = currentActiveRT;

            KeypointListObject obj = new KeypointListObject();
            obj.keypoints_gt = new Dictionary<string, List<List<KeypointObject>>>();
            List<List<KeypointObject>> SceneKeyPoints = new List<List<KeypointObject>>();

            for (int i = 0; i < instantiated_models.Count; ++i)
            {
                List<KeypointObject> instanceKeyPoints = new List<KeypointObject>();
                Transform model = instantiated_models[i].transform;
                Matrix4x4 worldToModel = Matrix4x4.TRS(model.position, model.rotation, Vector3.one).inverse;

                foreach (var keypointObject in instantiated_models[i].GetComponentsInChildren<Transform>().Where(child => child.CompareTag("Keypoint")))
                {
                    KeypointObject keypoint = new KeypointObject();
                    // position in the BOP model frame of the exported model and poses (see exportModel): mm, x mirrored
                    Vector3 modelPosition = worldToModel.MultiplyPoint3x4(keypointObject.position);
                    modelPosition.x = -modelPosition.x;
                    keypoint.loc_t_l2m = new VectorObject();
                    keypoint.loc_t_l2m.vector = GeometryUtils.convertUnityToMm(modelPosition);
                    var screenCo = camera.WorldToScreenPoint(keypointObject.position);
                    keypoint.screen_co = new Vector2Int((int)Math.Round(screenCo.x), (int)Math.Round(camera.pixelHeight - screenCo.y));
                    // screenCo counts y from the bottom, like the pixels of depthText; z is the distance along the view direction, like the depth
                    if (screenCo.z > 0 && screenCo.x >= 0 && screenCo.x < depthText.width
                     && screenCo.y >= 0 && screenCo.y < depthText.height)
                    {
                        float depth = GeometryUtils.convertMmToUnity(depthText.GetPixel((int)screenCo.x, (int)screenCo.y).r * depthRange);
                        // depth 0: nothing is drawn there, so nothing is in front of the keypoint
                        keypoint.isVisible = depth <= 0 || screenCo.z - depth < GeometryUtils.convertMmToUnity(dataset.keypointDepthMargin);
                    }
                    else
                        keypoint.isVisible = false;
                    instanceKeyPoints.Add(keypoint);
                }
                SceneKeyPoints.Add(instanceKeyPoints);

            }

            UnityEngine.Object.Destroy(depthText);

            obj.keypoints_gt[fileID.ToString()] = SceneKeyPoints;
            string text = obj.Serialize().ToString();
            appendToJSON(getFullPath()+ "keyPoints_gt.json" , text);
        }

        public void exportObjectData(List<UnityEngine.GameObject> instantiated_models, Camera camera, int fileID)
        {
            // exporting scene ground truth metadata
            PoseListObject obj = new PoseListObject();
            obj.scene_gt = new Dictionary<string, List<PoseObject>>();
            List<PoseObject> poses = new List<PoseObject>();

            foreach (GameObject model in instantiated_models)
            {
                Matrix4x4 viewMat = GeometryUtils.getModelViewMatrix(model.transform, camera);
                Vector3 translation = new Vector3(viewMat[0, 3], viewMat[1, 3], viewMat[2, 3]);

                PoseObject pose = new PoseObject();
                pose.cam_R_m2c = new Matrix3x3Object();
                pose.cam_R_m2c.mat = viewMat;
                pose.cam_t_m2c = new VectorObject();
                pose.cam_t_m2c.vector = GeometryUtils.convertUnityToMm(translation);
                var idExportData = getExportIdOfModel(model);
                pose.obj_id = idExportData.id;

                if (instantiated_models.Count > dataset.maxSegmentationObjects)
                {
                    var temp = model.GetComponent<FalseColor>();
                    if (temp != null)
                        pose.falseColor = temp.falseColor;
                    else
                    {
                        Debug.LogError("No false color attached to export object: " + model.name);
                        pose.falseColor = Color.black;
                    }
                }
                else
                    pose.falseColor = Color.black;

                if (!idExportData.exported)
                {
                    if (dataset.exportModels)
                    {
                        string modelFile = getModelFile(idExportData.id);
                        ensureDir(Path.GetDirectoryName(modelFile));
                        exportModel(model, modelFile);
                    }
                    idExportData.exported = true;
                    obj_name_to_id[model.name] = idExportData;
                }
                exportModelIdOnce(model.name, idExportData.id);
                poses.Add(pose);
            }

            obj.scene_gt[fileID.ToString()] = poses;
            string text = obj.Serialize().ToString();
            appendToJSON(getFullPath()+ "scene_gt.json", text);
        }

        // model names whose id is already in the model_id.json of an output folder. Kept per folder, so every scene
        // folder (e.g. a new day of the ProductionDayIterator) gets its own complete model_id.json. The ids themselves
        // (obj_name_to_id) stay the same over all folders.
        private readonly Dictionary<string, HashSet<string>> modelIdsWrittenPerFolder = new Dictionary<string, HashSet<string>>();

        private void exportModelIdOnce(string modelName, int id)
        {
            string folder = getFullPath();
            if (!modelIdsWrittenPerFolder.TryGetValue(folder, out var written))
                modelIdsWrittenPerFolder[folder] = written = new HashSet<string>();
            if (written.Add(modelName))
                exportModelId(modelName, id);
        }

        private void exportModelId(string modelName, int id)
        {
            var n = new JSONObject();
            n[id.ToString()] = modelName;
            appendToJSON(getFullPath()+ "model_id.json", n.ToString());
        }

        /// <summary>
        /// Writes all meshes of the model as one PLY in the BOP model frame used by the poses in scene_gt.json:
        /// relative to the model root (position and rotation, scale applied to the vertices), in mm, with x mirrored
        /// (see GeometryUtils.getModelViewMatrix). Includes skinned meshes in their current pose.
        /// </summary>
        public static void exportModel(GameObject model, String filename)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            bool allNormals = true, allUVs = true;

            Matrix4x4 worldToModel = Matrix4x4.TRS(model.transform.position, model.transform.rotation, Vector3.one).inverse;
            var parts = new List<(Mesh mesh, Matrix4x4 localToWorld, bool temporary)>();
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
                if (filter.sharedMesh != null)
                    parts.Add((filter.sharedMesh, filter.transform.localToWorldMatrix, false));
            foreach (var skinned in model.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                if (skinned.sharedMesh == null)
                    continue;
                var baked = new Mesh();
                skinned.BakeMesh(baked); // current pose, in the renderer's local space without its scale
                parts.Add((baked, skinned.transform.localToWorldMatrix, true));
            }

            try
            {
                foreach (var (mesh, localToWorld, temporary) in parts)
                {
                    if (!mesh.isReadable && !Application.isEditor)
                    {
                        Debug.LogWarning($"PLY export of {model.name}: mesh {mesh.name} is not readable (enable Read/Write), skipped.");
                        continue;
                    }
                    Matrix4x4 toModel = worldToModel * localToWorld;
                    Matrix4x4 normalMatrix = toModel.inverse.transpose;
                    // mirroring x flips the triangle orientation, a mirrored transform (negative scale) flips it back
                    float determinant = Vector3.Dot(Vector3.Cross(toModel.GetColumn(0), toModel.GetColumn(1)), toModel.GetColumn(2));
                    bool reverseWinding = determinant >= 0;

                    Vector3[] meshVertices = mesh.vertices; // read once: every access returns a new copy
                    Vector3[] meshNormals = mesh.normals;
                    Vector2[] meshUVs = mesh.uv;
                    bool hasNormals = meshNormals.Length == meshVertices.Length;
                    bool hasUVs = meshUVs.Length == meshVertices.Length;
                    allNormals &= hasNormals;
                    allUVs &= hasUVs;

                    int offset = positions.Count;
                    for (int v = 0; v < meshVertices.Length; ++v)
                    {
                        Vector3 p = toModel.MultiplyPoint3x4(meshVertices[v]);
                        p.x = -p.x;
                        positions.Add(GeometryUtils.convertUnityToMm(p));
                        Vector3 n = hasNormals ? normalMatrix.MultiplyVector(meshNormals[v]).normalized : Vector3.zero;
                        n.x = -n.x;
                        normals.Add(n);
                        uvs.Add(hasUVs ? meshUVs[v] : Vector2.zero);
                    }

                    for (int subMesh = 0; subMesh < mesh.subMeshCount; ++subMesh)
                    {
                        MeshTopology topology = mesh.GetTopology(subMesh);
                        int[] indices = mesh.GetIndices(subMesh);
                        if (topology == MeshTopology.Triangles)
                        {
                            for (int t = 0; t + 2 < indices.Length; t += 3)
                                addTriangle(triangles, offset, indices[t], indices[t + 1], indices[t + 2], reverseWinding);
                        }
                        else if (topology == MeshTopology.Quads)
                        {
                            for (int q = 0; q + 3 < indices.Length; q += 4)
                            {
                                addTriangle(triangles, offset, indices[q], indices[q + 1], indices[q + 2], reverseWinding);
                                addTriangle(triangles, offset, indices[q], indices[q + 2], indices[q + 3], reverseWinding);
                            }
                        }
                        // lines and points have no surface: not exported
                    }
                }

                if (positions.Count == 0)
                {
                    Debug.LogWarning("PLY export of " + model.name + ": no meshes found.");
                    return;
                }
                // normals / uvs are only written when every part has them, otherwise the file would mix real and empty values
                PLYExporter.WritePly(filename, positions, allNormals ? normals : null, allUVs ? uvs : null, triangles);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Failed to export model " + model.name + " to ply format.\n" + e.Message);
            }
            finally
            {
                foreach (var part in parts)
                    if (part.temporary)
                        UnityEngine.Object.Destroy(part.mesh);
            }
        }

        private static void addTriangle(List<int> triangles, int offset, int a, int b, int c, bool reverseWinding)
        {
            triangles.Add(offset + a);
            triangles.Add(offset + (reverseWinding ? c : b));
            triangles.Add(offset + (reverseWinding ? b : c));
        }
    }
}
