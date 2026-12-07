using System.Data;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering;
using Assets.Scripts.io.FM;
using Assets.Scripts.io;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

public class MainExporter : MonoBehaviour
{
    public MainExportData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    private Camera _bakingCamera;
    private Camera bakingCamera { 
        get { if (_bakingCamera == null)
            {
                GameObject bakingCameraObject = new GameObject("BakingCamera");
                bakingCameraObject.transform.SetParent(mainCamera.transform, false);

                //bakingCameraObject.SetActive(false);
                _bakingCamera = bakingCameraObject.gameObject.AddComponent<Camera>();
                _bakingCamera.CopyFrom(mainCamera);
                _bakingCamera.targetTexture = null;
                //_bakingCamera.targetDisplay = 1;

                int layerIndex = LayerMask.NameToLayer("DefectMissingPart");
                _bakingCamera.cullingMask |= (1 << layerIndex);
            }
            return _bakingCamera;
        }
    }
    private Camera _mainCamera;
    private Camera mainCamera { get { 
            if (_mainCamera == null) 
                _mainCamera = Camera.main;
            int layerIndex = LayerMask.NameToLayer("DefectMissingPart");
            _mainCamera.cullingMask &= ~(1 << layerIndex); 
            return _mainCamera; } 
    }
    //texture Of the maincamera
    private RenderTexture renderTexture = null;

    private int currentFrame = -2;
    public int fileCounter { get; private set; }

    // runtime copies of dataset settings that are adjusted at start, so the dataset asset is never changed by running the scene
    private int numberOfImages;
    private Vector2Int resolution;
    public bool capturing { get; set; } = false;

    // the exporters that are enabled when the scene starts: the only ones that are set up and used
    public ExportDatasetInterface[] exporters { get; private set; }
    // all exporters with their state at the start, to warn when one is switched on or off while running
    private ExportDatasetInterface[] allExporters;
    private bool[] exporterEnabled;
    private MainRandomizer randomizer = null;


    public event Action endOfDatasetGeneration;
    public event Action renderStart;
    public event Action renderEnd;
    // end of the render without defects, only has subscribers with dataset.splitDefectRendering (they save the image without defects)
    public event Action renderWithoutDefectsEnd;

    // Set in Awake from dataset.splitDefectRendering
    private bool stopTimeWhenRendering = true;                     // both renders of a split render must show the same scene

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Awake()
    {
        allExporters = GetComponentsInChildren<ExportDatasetInterface>(); // also the switched off ones
        exporterEnabled = allExporters.Select(exporter => exporter.enabled).ToArray();
        exporters = allExporters.Where(exporter => exporter.enabled).ToArray();
        randomizer = GameObject.FindGameObjectWithTag("Generator").GetComponent<MainRandomizer>();

        if (!checkDatasetSettings())
        {
            enabled = false; // no Update with missing settings: play mode only stops at the end of the frame
            UnityEditor.EditorApplication.isPlaying = false;
            Application.Quit();
            return;
        }

        fileCounter = dataset.startFileCounter;
        GeometryUtils.setUnityScale(dataset.mmToUnityDistanceScale);

        sceneIterator = this.GetComponent<SceneIteratorInterface>();
        if (sceneIterator != null && sceneIterator.enabled)
            iteratorSceneNumber = sceneIterator.sceneNumber;
        if (sceneIterator != null && !sceneIterator.enabled)
            sceneIterator = null; // switched off, or it switched itself off (e.g. no input)

        setupRenderTextures();
        foreach (ExportDatasetInterface exporter in exporters)
        {
            exporter.setup(mainCamera, bakingCamera, dataset.outputPath, dataset.sceneId + (iteratorSceneNumber ?? 0));
            renderStart += () => { exporter.onRenderStart(mainCamera, fileCounter); };
            renderEnd += () => { StartCoroutine(exporter.exportFrame(randomizer.getExportObjects(), mainCamera, fileCounter)); };
        }

        // Split defect rendering: render without defects and save it (Update adds the defects the next frame and renders again)
        stopTimeWhenRendering = dataset.stopSimulationTimeCompletly;
        if (dataset.splitDefectRendering)
        {
            stopTimeWhenRendering = true;
            foreach (ExportDatasetInterface exporter in exporters)
                renderWithoutDefectsEnd += () => { StartCoroutine(exporter.exportFrameWithoutDefects(mainCamera, fileCounter)); };
        }

        if (sceneIterator != null)
        {
            numberOfImages = -1; // the scene iterator decides when the dataset ends
            sceneIterator.NewSceneLoaded += () => { fileCounter = 0; datasetPrepared = false; };
            sceneIterator.NewSceneLoaded += newIteratorScene;
            sceneIterator.LastSceneEnded += () => { capturing = false; confirmDelete = true; };
            sceneIterator.LastSceneEnded += () => { endOfDatasetGeneration?.Invoke(); };

            randomizer.setSceneIterator(sceneIterator);
        }
    }

    private void OnDestroy()
    {
        ImageSaver.ReleaseAll(); // the savers are shared by all exporters
    }

    // With split defect rendering both material phases must run for every image (interval 1): materials that are
    // kept from an earlier image still carry its defects (defects are painted into the material textures).
    private void warnSplitDefectRenderingIntervals()
    {
        if (!dataset.splitDefectRendering || !dataset.separateUpdates)
            return;
        foreach (var phase in new[] { MainRandomizerData.RandomizerTypes.MaterialBase, MainRandomizerData.RandomizerTypes.MaterialDefect })
        {
            var interval = getPhaseInterval(phase, dataset.updateIntervals);
            if (interval != null && interval.interval > 1) // with interval 1 the offset makes no difference
                Debug.LogWarning($"Split defect rendering with separate updates: the {phase} phase follows the {interval.randomizerType} interval " +
                                 $"(interval {interval.interval}), but it needs to run for every image (interval 1). " +
                                 "The current settings can lead to unspecified behaviour.", this);
        }
    }

    // The phases (update types) of an image, in order: the objects spawn before anything works on them, the defects come last.
    // Within a phase the randomizers run in the order of the hierarchy.
    public static IReadOnlyList<MainRandomizerData.RandomizerTypes> phases { get { return phaseOrder; } }
    private static readonly MainRandomizerData.RandomizerTypes[] phaseOrder =
    {
        MainRandomizerData.RandomizerTypes.Object,
        MainRandomizerData.RandomizerTypes.View,
        MainRandomizerData.RandomizerTypes.Light,
        MainRandomizerData.RandomizerTypes.Default,
        MainRandomizerData.RandomizerTypes.MaterialBase,
        MainRandomizerData.RandomizerTypes.MaterialDefect,
    };

    // filter for runActivePhases
    private static readonly MainRandomizerData.RandomizerTypes[] defectPhase = { MainRandomizerData.RandomizerTypes.MaterialDefect };

    private SceneIteratorInterface sceneIterator = null;
    private int? iteratorSceneNumber = null; // number of the scene of the scene iterator, null: scenes are counted

    // A new scene of the scene iterator: its output folder and, for a numbered scene, its random numbers
    private void newIteratorScene()
    {
        iteratorSceneNumber = sceneIterator.sceneNumber;
        foreach (var exporter in exporters)
            if (iteratorSceneNumber.HasValue)
                exporter.setSceneId(dataset.sceneId + iteratorSceneNumber.Value);
            else
                exporter.incrementSceneId();
        if (iteratorSceneNumber.HasValue)
            randomizer.startSceneSeed(iteratorSceneNumber.Value);
    }

    private bool datasetPrepared = false; // clear / resume of the exporters is done for the current scene folder
    private bool confirmDelete = true;    // ask before files of an earlier run are deleted (once per recording)

    // Before the first image of a scene folder is recorded: remove the data of an earlier run, completely for a new dataset
    // (image 0), from this image on for a dataset that is resumed. False when the user does not want that.
    private bool prepareDataset()
    {
        int count = exporters.SelectMany(exporter => exporter.existingFiles(fileCounter)).Distinct().Count();
        if (count > 0 && confirmDelete)
        {
            string images = fileCounter > 0 ? $"image {fileCounter} and later (resume)" : "all images (new dataset)";
            if (!UnityEditor.EditorUtility.DisplayDialog("Existing dataset",
                $"The output folder already has data:\n{dataset.outputPath}\n\n{count} files will be deleted: {images}. " +
                "Data in the next scene folders of this recording is deleted as well.", "Delete and record", "Cancel"))
                return false;
            confirmDelete = false;
        }

        var modelNames = randomizer.getExportModelNames().ToList();
        foreach (ExportDatasetInterface exporter in exporters)
        {
            if (fileCounter > 0)
                exporter.resume(fileCounter);
            else
                exporter.clear();
            // after resume: the ids restored from the earlier run stay, only new models get an id
            exporter.registerExportModels(modelNames);
        }
        return true;
    }

    // Run the phases that are active for image fileCounter (getActivePhases, the intervals only with separate updates), in phaseOrder.
    // skipFilter true: the phases in filter are skipped (no filter: all active phases). false: only the phases in filter run.
    private void runActivePhases(MainRandomizerData.RandomizerTypes[] filter = null, bool skipFilter = true)
    {
        // only read, the dataset asset is never changed
        var updateIntervals = dataset.separateUpdates ? dataset.updateIntervals : null;
        var phases = getActivePhases(updateIntervals).Where(phase => (filter != null && filter.Contains(phase)) != skipFilter).ToList();
        runRandomizePhases(phases);
    }

    // Randomize these phases now, in phaseOrder, without checking the update intervals (e.g. from the GUI).
    // Call randomizer.beginUpdate / endUpdate around it for a new image.
    public void runRandomizePhases(IEnumerable<MainRandomizerData.RandomizerTypes> phases)
    {
        foreach (var phase in phaseOrder)
            if (phases.Contains(phase))
                randomizer.Randomize(phase);
    }

    // The phases that are active for image fileCounter, in phaseOrder. A phase uses its own update interval; without one
    // MaterialBase and MaterialDefect use the Material interval, and then (like the others) the Default interval.
    // Without an interval at all, or without a list (no separate updates), the phase is active.
    private List<MainRandomizerData.RandomizerTypes> getActivePhases(MainRandomizerData.RandomizerUpdateIntervals[] updateIntervals)
    {
        uint image = (uint)Math.Max(0, fileCounter);
        var activePhases = new List<MainRandomizerData.RandomizerTypes>();
        foreach (var phase in phaseOrder)
        {
            var interval = getPhaseInterval(phase, updateIntervals);
            if (interval == null || isDue(interval, image))
                activePhases.Add(phase);
        }
        return activePhases;
    }

    // The interval a phase follows: its own, for MaterialBase and MaterialDefect then the Material one, then the Default one.
    // Null when there is none (or no list): the phase runs for every image.
    private static MainRandomizerData.RandomizerUpdateIntervals getPhaseInterval(MainRandomizerData.RandomizerTypes phase, MainRandomizerData.RandomizerUpdateIntervals[] updateIntervals)
    {
        if (updateIntervals == null)
            return null;
        var interval = getInterval(phase, updateIntervals);
        if (interval == null && (phase == MainRandomizerData.RandomizerTypes.MaterialBase || phase == MainRandomizerData.RandomizerTypes.MaterialDefect))
            interval = getInterval(MainRandomizerData.RandomizerTypes.Material, updateIntervals);
        return interval ?? getInterval(MainRandomizerData.RandomizerTypes.Default, updateIntervals);
    }

    // The interval of exactly this type, null when there is none
    private static MainRandomizerData.RandomizerUpdateIntervals getInterval(MainRandomizerData.RandomizerTypes type, MainRandomizerData.RandomizerUpdateIntervals[] updateIntervals)
    {
        foreach (var updateInterval in updateIntervals)
            if (updateInterval.randomizerType == type)
                return updateInterval;
        return null;
    }

    private static bool isDue(MainRandomizerData.RandomizerUpdateIntervals updateInterval, uint image)
    {
        return (image + updateInterval.offset) % Math.Max(updateInterval.interval, 1) == 0;
    }

    private bool checkDatasetSettings()
    {
        if (dataset == null)
        {
            Debug.LogError("No dataset selected. Please link a dataset file to the main generator.");
            return false;
        }

        numberOfImages = dataset.numberOfImages;
        resolution = dataset.resolution;
        if (resolution.x <= 0)
            resolution.x = 1024;
        if (resolution.y <= 0)
            resolution.y = 1024;

        warnSplitDefectRenderingIntervals();

        return true;
    }

    // The masks are rendered by the baking camera, which must see exactly what the main camera sees. It has no target texture
    // (so its own aspect is that of the Game window) and the randomizers only change the main camera, so copy the projection
    // every frame, after the randomizers.
    void LateUpdate()
    {
        if (_bakingCamera == null)
            return;
        _bakingCamera.nearClipPlane = mainCamera.nearClipPlane;
        _bakingCamera.farClipPlane = mainCamera.farClipPlane;
        _bakingCamera.projectionMatrix = mainCamera.projectionMatrix;
    }

    // Update is called once per frame
    // Exporters are chosen when the scene starts. Switching one on or off while running changes nothing.
    private void warnSwitchedExporters()
    {
        for (int i = 0; i < allExporters.Length; ++i)
        {
            if (allExporters[i] == null || allExporters[i].enabled == exporterEnabled[i])
                continue;
            exporterEnabled[i] = allExporters[i].enabled;
            Debug.LogWarning($"Switching exporters on or off while running is not supported: {allExporters[i].GetType().Name} on '{allExporters[i].name}' " +
                $"keeps running {(exporters.Contains(allExporters[i]) ? "(it was on at the start)" : "switched off (it was off at the start)")}. Restart the scene to change the exporters.", allExporters[i]);
        }
    }

    void Update()
    {
        warnSwitchedExporters();
        if (currentFrame == -2)
        {
            currentFrame = 0;

            if (iteratorSceneNumber.HasValue) // the first scene of the scene iterator
                randomizer.startSceneSeed(iteratorSceneNumber.Value);
            randomizer.beginUpdate();
            runActivePhases();
        }

        if (capturing)
        {
            // randomize (without the defect phase) -> physics -> render -> defect phase -> render -> export.
            // With split defect rendering the first render is saved without defects (renderWithoutDefectsEnd, the frame
            // before addDefectsFrame) and the defect phase runs after it; otherwise it runs right after the render start.
            int startRandomizationFrame = 0;
            int renderStartFrame = dataset.numPhysicsFrames;
            int addDefectsFrame = renderStartFrame + 1;
            if (dataset.splitDefectRendering)
                addDefectsFrame += dataset.numRenderFrames;
            int renderEndFrame = addDefectsFrame + dataset.numRenderFrames;

            if (currentFrame == startRandomizationFrame)
            {
                if (!datasetPrepared && !prepareDataset())
                {
                    capturing = false;
                    endOfDatasetGeneration?.Invoke(); // updates the record button
                    return;
                }
                datasetPrepared = true;

                randomizer.beginUpdate();
                runActivePhases(defectPhase, skipFilter: true);

                Time.timeScale = 10.0f;
                // a fixed time per frame instead of the real frame time: always 5 physics steps per frame (0.1 s), so a seed
                // gives the same scene on every PC (and with time running while rendering, the same motion)
                Time.captureDeltaTime = 0.01f;
                mainCamera.enabled = false;
            }
            if (currentFrame == renderStartFrame)
            {
                renderStart?.Invoke();

                Time.timeScale = stopTimeWhenRendering ? 0.0f : 1.0f;
                mainCamera.enabled = true;

                PathTracing raytraceSettings;
                MainRandomizer.raytracingSettings.profile.TryGet<PathTracing>(out raytraceSettings);
                if (raytraceSettings != null)
                {
                    raytraceSettings.maximumSamples.overrideState = true;
                    raytraceSettings.maximumSamples.value = Math.Max(1, dataset.numRenderFrames - 1);
                }

            }
            if(currentFrame == addDefectsFrame -1)
                renderWithoutDefectsEnd?.Invoke();
            if (currentFrame == addDefectsFrame)
                runActivePhases(defectPhase, skipFilter: false);
            if (currentFrame == renderEndFrame)
            {
                renderEnd?.Invoke();
                fileCounter++;

            }
            else if (currentFrame > renderEndFrame) // update randomize the frame after the save frame to make sure save is completed correctly
            {
                randomizer.endUpdate();
                currentFrame = 0;
                mainCamera.enabled = false;
                return;//dont start frame counter on 1
            }
            if (isLastImageDone())
            {
                capturing = false;
                endOfDatasetGeneration?.Invoke();
            }
            currentFrame++;
        }
        else if (currentFrame != -1)
        {
            Time.timeScale = 1.0f;
            Time.captureDeltaTime = 0; // real time again
            mainCamera.enabled = true;
            currentFrame = -1;
        }

    }

    // Done at numberOfImages, so a resumed dataset ends at the same number. When it starts after that number it would
    // never get there: then numberOfImages are made from the start. Never done with a negative numberOfImages.
    private bool isLastImageDone()
    {
        return numberOfImages >= 0
            && (fileCounter == numberOfImages || fileCounter == dataset.startFileCounter + numberOfImages);
    }

    private void setupRenderTextures()
    {
        if (dataset.renderHDR)
            renderTexture = new RenderTexture(resolution.x, resolution.y, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
        else
            renderTexture = new RenderTexture(resolution.x, resolution.y, 24); // 8 bit, tonemapped by HDRP

        if (mainCamera != null)
        {
            mainCamera.targetTexture = renderTexture;
            if (dataset.renderHDR)
                disableTonemapping(mainCamera);
        }
    }

    // HDR: no tonemapping on the main camera (a frame setting override, only for this play session), otherwise HDRP maps
    // the image to 0..1 before it reaches the float render target. Exposure is still applied.
    private static void disableTonemapping(Camera camera)
    {
        var cameraData = camera.GetComponent<HDAdditionalCameraData>();
        if (cameraData == null)
        {
            Debug.LogWarning($"Render HDR: camera '{camera.name}' has no HDAdditionalCameraData, tonemapping stays on.");
            return;
        }
        var tonemapping = FrameSettingsField.Tonemapping;
        cameraData.customRenderingSettings = true;
        cameraData.renderingPathCustomFrameSettingsOverrideMask.mask[(uint)tonemapping] = true;
        cameraData.renderingPathCustomFrameSettings.SetEnabled(tonemapping, false);
    }
}
