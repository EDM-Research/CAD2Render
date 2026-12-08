//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering;
using System.IO;

using System;
using UnityEditor.UIElements;
using UnityEditor;
using UnityEngine.UIElements;
using System.Text.RegularExpressions;
using UnityEngine.SceneManagement;

using Assets.Scripts.io;
using Assets.Scripts.io.BOP;

//using UnityEngine.Profiling;


[AddComponentMenu("Cad2Render/Main Randomizer")]
public class MainRandomizer : MonoBehaviour
{
    [Header("Dataset")]
    [Tooltip("DatasetInformation containing settings for data generation.")]
    public MainRandomizerData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }



    private SceneIteratorInterface sceneIterator = null;

    private RandomNumberGenerator rng;

    static public Volume renderSettings { get; private set; }
    static public Volume raytracingSettings { get; private set; }
    static public Volume postProcesingSettings { get; private set; }

    // Start is called before the first frame update
    void Start()
    {
        rng = new RandomNumberGenerator(dataset.seed);

        var temp = GameObject.FindGameObjectWithTag("EnvironmentSettings");
        if (temp != null)
        {
            renderSettings = temp.transform.Find("Rendering Settings")?.gameObject?.GetComponent<Volume>();
            raytracingSettings = temp.transform.Find("Ray Tracing Settings")?.gameObject?.GetComponent<Volume>();
            postProcesingSettings = temp.transform.Find("PostProcessing")?.gameObject?.GetComponent<Volume>();
        }
        // sharedProfile: the first access to .profile makes a runtime copy, so the profile asset is never changed
        if (renderSettings != null && dataset.renderProfile != null)
            renderSettings.sharedProfile = dataset.renderProfile;

        if (raytracingSettings != null && dataset.rayTracingProfile != null)
            raytracingSettings.sharedProfile = dataset.rayTracingProfile;

        if (postProcesingSettings != null && dataset.postProcesingProfile != null)
            postProcesingSettings.sharedProfile = dataset.postProcesingProfile;
    }

    public List<GameObject> getExportObjects()
    {
        //return getVisibleExportObjects();

        return ExportObjects();
    }

    // The objects to export, in the order of their false color id: the order Unity finds them in is not defined, every
    // exporter (and every file of the BOP export) must use the same order. Objects without a false color come last.
    public static List<GameObject> ExportObjects()
    {
        return GameObject.FindGameObjectsWithTag("ExportInstanceInfo")
            .OrderBy(exportObject => exportObject.TryGetComponent(out FalseColor falseColor) && falseColor.objectId >= 0 ? falseColor.objectId : int.MaxValue)
            .ToList();
    }
    public List<GameObject> getVisibleExportObjects()
    {
        var fullList = new List<GameObject>(GameObject.FindGameObjectsWithTag("ExportInstanceInfo"));
        var filteredList = new List<GameObject>();

        foreach (var exportObject in fullList)
        {
            foreach (var renderer in exportObject.GetComponentsInChildren<Renderer>())
            {
                if (renderer.isVisible)
                {
                    filteredList.Add(exportObject);
                    break;
                }
            }
        }

        return filteredList;
    }

    // Names of all models the active randomizers can spawn for export (see RandomizerInterface.getExportModelNames)
    public IEnumerable<string> getExportModelNames()
    {
        return GetComponentsInChildren<RandomizerInterface>()
            .Where(child => child.isActiveAndEnabled && child.checkSettings())
            .SelectMany(child => child.getExportModelNames())
            .Distinct();
    }

    // Call every active randomizer with this phase (an update type), each decides itself whether it randomizes.
    // The main exporter decides which phases run, in which order.
    public void Randomize(MainRandomizerData.RandomizerTypes phase)
    {
        foreach (RandomizerInterface child in this.GetComponentsInChildren<RandomizerInterface>())
            if (child.isActiveAndEnabled && child.checkSettings())
                child.Randomize(ref rng, sceneIterator, phase);
    }

    // Before the phases of a new image
    public void beginUpdate()
    {
        ColorEncoding.resetGlobalColorIndex();
    }

    // After the phases of an image (a phase that waits for the render without defects can still follow)
    public void endUpdate()
    {
        Resources.UnloadUnusedAssets();
        System.GC.Collect();

        if (sceneIterator != null)
        {
            sceneIterator.Next();
        }
    }

    // Random numbers of a numbered scene of the scene iterator: from the seed + the scene number
    public void startSceneSeed(int sceneNumber)
    {
        rng = new RandomNumberGenerator(dataset.seed + sceneNumber);
    }

    public void setSceneIterator(SceneIteratorInterface newSceneIterator)
    {
        sceneIterator = newSceneIterator;
    }
}
