using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Assets.Scripts.io
{
    public abstract class ExportDatasetInterface : MonoBehaviour
    {

        private int sceneId;
        private string baseOutputPath;
        protected string datasetPrefixPath;

        private void setupExportPath(string outputPath, int setSceneId) {
            baseOutputPath = outputPath; 
            sceneId = setSceneId; 
            setupExportPath(); 
        }
        public void setSceneId(int newSceneId)
        {
            sceneId = newSceneId;
            setupExportPath();
        }
        public void incrementSceneId() { 
            sceneId++;  
            setupExportPath(); 
        }

        public void setup(Camera mainCamera, Camera bakingCamera, string outputPath, int setSceneId)
        {
            setupExportPath(outputPath, setSceneId);
            setCustomVolume(bakingCamera);

            setupCustomPasses(mainCamera);
        }
        protected static CustomPassVolume customPassVolume;
        private void setCustomVolume(Camera bakingCamera)
        {
            if (customPassVolume != null)
                return;

            var customPasses = GameObject.FindGameObjectWithTag("CustomPass");
            customPassVolume = customPasses?.GetComponent<CustomPassVolume>();
            if (customPassVolume != null)
                return;

            if (customPasses == null)
            {
                customPasses = new GameObject();
                customPasses.name = "CustomPasses";
                customPasses.tag = "CustomPass";
            }
            customPassVolume = customPasses.AddComponent<CustomPassVolume>();
            customPassVolume.injectionPoint = CustomPassInjectionPoint.BeforeRendering;
            customPassVolume.targetCamera = bakingCamera;
        }
        protected abstract void setupExportPath();
        protected abstract void setupCustomPasses(Camera mainCamera);

        public virtual List<(string, RenderTexture)> getTextureOutputs() { return new List<(string, RenderTexture)>(); }

        public abstract IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID);
        // Only with MainExportData.splitDefectRendering: called at the end of the render without defects, before the
        // defects are added. The camera textures then hold the frame without defects. exportFrame follows for the same fileID.
        public virtual IEnumerator exportFrameWithoutDefects(Camera camera, int fileID) { yield break; }
        public virtual void onRenderStart(Camera camera, int fileID) { }

        // ---- start of a recording: called by the main exporter when the first image of a scene folder is recorded, never
        // before (so nothing is deleted by only running the scene)
        // Files of an earlier run for the images from fileID on: these are deleted by clear and resume.
        public virtual IEnumerable<string> existingFiles(int fileID) { yield break; }
        // A new dataset starts in this scene folder: remove everything of an earlier run.
        public virtual void clear() { deleteFiles(existingFiles(0)); }
        // The dataset in this scene folder continues at fileID: remove everything from that image on and restore the state
        // of the earlier run (e.g. ids).
        public virtual void resume(int fileID) { deleteFiles(existingFiles(fileID)); }
        // The models that can be exported, known at the start of the dataset (after clear or resume). Override to give them fixed ids.
        public virtual void registerExportModels(IEnumerable<string> modelNames) { }

        protected static void deleteFiles(IEnumerable<string> files)
        {
            foreach (string file in files.ToList())
                File.Delete(file);
        }

        // Exported files in a sub folder of the scene folder whose first number is firstId or higher
        protected IEnumerable<string> numberedFiles(string folder, int firstId)
        {
            string path = getFullPath() + folder;
            if (!Directory.Exists(path))
                yield break;
            foreach (string file in Directory.GetFiles(path))
            {
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (extension != ".png" && extension != ".jpg" && extension != ".exr" && extension != ".ply")
                    continue;
                Match number = Regex.Match(Path.GetFileName(file), @"\d+");
                if (number.Success && int.TryParse(number.Value, out int id) && id >= firstId)
                    yield return file;
            }
        }

        // Removes the entries with id firstId or higher from a file written with appendToJSON (one entry per line)
        protected static void trimJSON(string filename, int firstId)
        {
            if (!File.Exists(filename))
                return;
            var lines = File.ReadAllLines(filename).Select(line => line.Trim()).Where(line => line != "").ToList();
            var kept = new List<string>();
            for (int i = 0; i < lines.Count; ++i)
            {
                int start = i == 0 ? 1 : 0; // the { of the file
                string end = i == lines.Count - 1 ? "}" : ",";
                Match id = Regex.Match(lines[i], i == 0 ? @"^\{""(\d+)"":" : @"^""(\d+)"":");
                if (!id.Success || !lines[i].EndsWith(end))
                {
                    Debug.LogWarning("Could not remove the images from " + firstId + " on from " + filename + ": unexpected content. The file is not changed, it can contain images twice.");
                    return;
                }
                if (int.Parse(id.Groups[1].Value) < firstId)
                    kept.Add(lines[i].Substring(start, lines[i].Length - 1 - start));
            }
            if (kept.Count == 0)
                File.Delete(filename);
            else
                File.WriteAllText(filename, "{" + string.Join(",\n", kept) + "}");
        }

        protected string getFullPath()
        {
            if (string.IsNullOrEmpty(baseOutputPath))
            {
                Debug.LogError("The output path is not specified");
                baseOutputPath = "../renderings/newDataset/";
            }
            if (baseOutputPath[baseOutputPath.Length - 1] != '/' && baseOutputPath[baseOutputPath.Length - 1] != '\\')
                baseOutputPath += "/";
            return baseOutputPath + datasetPrefixPath + String.Format("{0:000000}/", sceneId);
        }
        protected static void ensureDir(string path)
        {
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(path);
            }
        }
        protected static void appendToJSON(string filename, string text)
        {
            // Append frame metadata to json file
            // if there is no file yet, create the data, otherwise append to json
            // this approach will truncate the last '}' out of the json file and appends an element to the dictionary by adding a ','

            if (!File.Exists(filename) || new FileInfo(filename).Length < 2)
            {
                using (FileStream fs = new FileStream(filename, FileMode.Create, FileAccess.Write))
                {
                    StreamWriter sw = new StreamWriter(fs);
                    sw.Write(text);
                    sw.Flush();
                }
            }
            else
            {
                using (FileStream fs = new FileStream(filename, FileMode.OpenOrCreate, FileAccess.ReadWrite))
                {
                    StreamWriter sw = new StreamWriter(fs);
                    long endPoint = fs.Length;
                    // Set the stream position to the end of the file.   
                    fs.Seek(endPoint - 1, SeekOrigin.Begin);
                    sw.WriteLine(',');
                    sw.Write(text.Substring(1));
                    sw.Flush();
                }
            }

        }
    }
}
