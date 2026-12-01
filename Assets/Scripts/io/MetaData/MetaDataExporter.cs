using SimpleJSON;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Assets.Scripts.io.MISC
{
    /// <summary>
    /// Writes the settings a scene folder is generated with, once per scene folder (at its first exported image):
    ///  - versionInfo.json: git version
    ///  - metadata.json: the Unity scene, and every exporter / scene iterator / randomizer with its settings
    ///  - *.asset: the settings assets, with the values that are in use (also when they are not saved to disk)
    /// Files of an earlier run are not removed: metadata.json lists the asset files that belong to the last run.
    /// </summary>
    public class MetadataExporter : ExportDatasetInterface
    {
        private MainRandomizer generator;
        // scene folders that already have their metadata
        private readonly HashSet<string> writtenFolders = new HashSet<string>();

        // Not delayed to a later frame: a scene iterator may already have moved on to the next scene folder by then
        public override IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            if (writtenFolders.Add(getFullPath()))
            {
                generator = GameObject.FindGameObjectWithTag("Generator")?.GetComponent<MainRandomizer>();
                ExportDatasetInfo(fileID);
            }
            yield break;
        }

        protected override void setupCustomPasses(Camera mainCamera){}

        protected override void setupExportPath()
        {
            datasetPrefixPath = "metadata/";
            ensureDir(getFullPath());
        }

        // ---- state of the export of one scene folder
        private JSONArray components;
        private JSONArray settingsFiles;
        private Dictionary<ScriptableObject, string> fileOfSettings;  // null: could not be written
        private HashSet<string> usedFileNames;
        private List<string> rawSettings;                             // component settings, inserted as text in metadata.json

        private void ExportDatasetInfo(int fileID)
        {
            components = new JSONArray();
            settingsFiles = new JSONArray();
            fileOfSettings = new Dictionary<ScriptableObject, string>();
            usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            rawSettings = new List<string>();

            // a part that fails is reported, the other parts are still written
            tryExport("version info", () => File.WriteAllText(getFullPath() + "versionInfo.json",
                JsonUtility.ToJson(PlanetaGameLabo.UnityGitVersion.GitVersion.version, true) + "\n"));
            tryExport("exporters", exportExporters);
            if (generator != null)
                tryExport("randomizers", exportRandomizers);
            tryExport("volumes", exportVolumes);
            tryExport("metadata.json", () => writeMetadataFile(fileID));
        }

        private static void tryExport(string part, Action export)
        {
            try { export(); }
            catch (Exception e) { Debug.LogWarning("Metadata export: failed to write the " + part + ".\n" + e); }
        }

        private void exportExporters()
        {
            var mainExporter = GetComponentInParent<MainExporter>(true);
            if (mainExporter == null)
            {
                addComponent("exporter", this, isActiveAndEnabled);
                return;
            }
            addComponent("exporter", mainExporter, mainExporter.isActiveAndEnabled);
            foreach (var exporter in mainExporter.GetComponentsInChildren<ExportDatasetInterface>(true))
                addComponent("exporter", exporter, exporter.isActiveAndEnabled);

            // the main exporter uses the first one
            var usedIterator = mainExporter.GetComponent<SceneIteratorInterface>();
            foreach (var iterator in mainExporter.GetComponentsInChildren<SceneIteratorInterface>(true))
                addComponent("sceneIterator", iterator, iterator == usedIterator && iterator.enabled);
        }

        private void exportRandomizers()
        {
            addComponent("mainRandomizer", generator, generator.isActiveAndEnabled);

            var randomizers = generator.GetComponentsInChildren<RandomizerInterface>(true);

            var usedHandlers = new HashSet<MaterialRandomizeHandler>();
            foreach (var handler in randomizers.OfType<MaterialRandomizeHandler>())
                if (handler.isActiveAndEnabled || isCalledByOtherRandomizer(handler))
                    usedHandlers.Add(handler);

            foreach (var randomizer in randomizers)
            {
                bool used = randomizer.isActiveAndEnabled
                    || (randomizer is MaterialRandomizeHandler materialHandler && usedHandlers.Contains(materialHandler));
                tryExport(randomizer.name + " randomizer", () => addComponent("randomizer", randomizer, used, randomizer.getDataset()));
            }

            foreach (var randomizer in generator.GetComponentsInChildren<MaterialRandomizerInterface>(true))
            {
                bool used = randomizer.isActiveAndEnabled
                    && randomizer.GetComponentsInParent<MaterialRandomizeHandler>(true).Any(usedHandlers.Contains);
                tryExport(randomizer.name + " material randomizer", () => addMaterialRandomizer(randomizer, used));
            }
        }

        // An object randomizer disables the material randomizer on its GameObject and calls it itself: its datasets then
        // contain those of the material randomizer
        private static bool isCalledByOtherRandomizer(MaterialRandomizeHandler handler)
        {
            ScriptableObject[] datasets = handler.getDataset();
            return handler.GetComponents<RandomizerInterface>().Any(other => other != handler && other.isActiveAndEnabled
                && other.getDataset().Any(dataset => dataset != null && datasets.Contains(dataset)));
        }

        private void addMaterialRandomizer(MaterialRandomizerInterface randomizer, bool used)
        {
            JSONObject entry = addComponent("materialRandomizer", randomizer, used, randomizer.getDataset());
            entry["priority"] = randomizer.getPriority(); // higher = first executed
        }

        // the volume profiles (of the main dataset, or the default ones of the scene): the original, and as <name>_inUse the
        // runtime copy the volume uses when there is one (with the values that were changed while running)
        private void exportVolumes()
        {
            foreach (var volume in new[] { MainRandomizer.renderSettings, MainRandomizer.raytracingSettings, MainRandomizer.postProcesingSettings })
            {
                if (volume == null)
                    continue;
                // .profile would create a copy when there is none yet
                VolumeProfile original = volume.sharedProfile;
                VolumeProfile inUse = volume.HasInstantiatedProfile() ? volume.profile : original;
                if (inUse != original && volume.isActiveAndEnabled)
                    exportSettings(inUse, (original != null ? original.name : inUse.name) + "_inUse");
                addComponent("volume", volume, volume.isActiveAndEnabled, original, inUse);
            }
        }

        /// <summary>
        /// Adds a component to metadata.json with the values of its own fields. When it is used, the settings assets it
        /// refers to (and its datasets) are written as well.
        /// </summary>
        private JSONObject addComponent(string role, Component component, bool used, params ScriptableObject[] datasets)
        {
            var entry = new JSONObject();
            entry["role"] = role;
            entry["type"] = component.GetType().Name;
            entry["object"] = hierarchyPath(component.transform);
            entry["used"] = used;
            entry["settings"] = settingsPlaceholder(rawSettings.Count);
            rawSettings.Add(EditorJsonUtility.ToJson(component, false));

            if (used)
            {
                var files = new JSONArray();
                foreach (ScriptableObject dataset in datasets)
                    if (dataset != null)
                        addFile(files, exportSettings(dataset));
                if (!(component is Volume)) // the profile in use is in datasets
                    foreach (ScriptableObject settings in referencedSettings(component))
                        addFile(files, exportSettings(settings));
                entry["settingsFiles"] = files;
            }
            components.Add(entry);
            return entry;
        }

        private static string settingsPlaceholder(int index) { return "@@settings" + index + "@@"; }

        private static void addFile(JSONArray files, string file)
        {
            if (file == null)
                return;
            foreach (JSONNode existing in files.Children)
                if (existing.Value == file)
                    return;
            files.Add(file);
        }

        // Settings assets in the serialized fields of a component or of other settings
        private static List<ScriptableObject> referencedSettings(Object source)
        {
            var result = new List<ScriptableObject>();
            using (var serialized = new SerializedObject(source))
            {
                SerializedProperty property = serialized.GetIterator();
                while (property.Next(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference
                        && property.objectReferenceValue is ScriptableObject settings && !result.Contains(settings))
                        result.Add(settings);
            }
            return result;
        }

        /// <summary>Writes the settings (once) and the settings they refer to. Returns the file name, null when it failed.</summary>
        private string exportSettings(ScriptableObject settings, string name = null)
        {
            if (fileOfSettings.TryGetValue(settings, out string known))
                return known;

            string file = uniqueFileName(name ?? settings.name);
            fileOfSettings[settings] = file; // before the references: they can refer back
            try
            {
                writeSettingsFile(settings, getFullPath() + file);

                var entry = new JSONObject();
                entry["file"] = file;
                entry["type"] = settings.GetType().Name;
                entry["asset"] = AssetDatabase.GetAssetPath(settings); // empty: not saved as an asset
                settingsFiles.Add(entry);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Metadata export: failed to write the settings " + settings.name + ".\n" + e);
                fileOfSettings[settings] = null;
                return null;
            }

            // the components of a volume profile are in the file of the profile
            if (!(settings is VolumeProfile))
                foreach (ScriptableObject referenced in referencedSettings(settings))
                    exportSettings(referenced);
            return file;
        }

        // Writes copies: the values in memory, without changing (or marking as changed) the asset itself
        private static void writeSettingsFile(ScriptableObject settings, string path)
        {
            var copies = new List<Object>();
            try
            {
                ScriptableObject copy = Object.Instantiate(settings);
                copies.Add(copy);
                copy.name = settings.name;
                if (copy is VolumeProfile profile)
                {
                    for (int i = 0; i < profile.components.Count; ++i)
                    {
                        VolumeComponent original = profile.components[i];
                        if (original == null)
                            continue;
                        VolumeComponent componentCopy = Object.Instantiate(original);
                        copies.Add(componentCopy);
                        componentCopy.name = original.name;
                        profile.components[i] = componentCopy;
                    }
                }
                InternalEditorUtility.SaveToSerializedFileAndForget(copies.ToArray(), path, true);
            }
            finally
            {
                foreach (Object copy in copies)
                    Object.DestroyImmediate(copy);
            }
        }

        private string uniqueFileName(string name)
        {
            if (string.IsNullOrEmpty(name))
                name = "unnamed";
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');

            string file = name + ".asset";
            for (int i = 2; !usedFileNames.Add(file); ++i)
                file = name + "_" + i + ".asset";
            return file;
        }

        private static string hierarchyPath(Transform transform)
        {
            string path = transform.name;
            for (Transform parent = transform.parent; parent != null; parent = parent.parent)
                path = parent.name + "/" + path;
            return path;
        }

        private void writeMetadataFile(int fileID)
        {
            Scene scene = SceneManager.GetActiveScene();
            var metadata = new JSONObject();
            metadata["scene"] = scene.name;
            metadata["scenePath"] = scene.path;
            metadata["unityVersion"] = Application.unityVersion;
            metadata["exportDate"] = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture);
            metadata["firstFileId"] = fileID; // file counter of the image at which this was written (0 based)
            metadata["settingsFiles"] = settingsFiles;
            metadata["components"] = components;

            // inserted as text: parsing would round the 64 bit ids of references
            string text = metadata.ToString(4);
            for (int i = 0; i < rawSettings.Count; ++i)
                text = text.Replace("\"" + settingsPlaceholder(i) + "\"", rawSettings[i]);
            File.WriteAllText(getFullPath() + "metadata.json", text + "\n");
        }
    }
}
