//Copyright (c) 2020 Nick Michiels <nick.michiels@uhasselt.be>, Hasselt University, Belgium, All rights reserved.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

//[System.Serializable]
//public class Location {
//	public string ID;
//	public string path;
//	public string extension;
//	public string videoFile;
//}

[HelpURL("Documentation/DatasetInformation.html")] // TODO
[CreateAssetMenu(fileName = "Untitled Dataset", menuName = "Cad2Render/Export settings/New export Settings", order = 2)]
public class MainExportData : ScriptableObject {
    //public enum Parametersource { Forced, AutoDetect, TextFile }
    //public DatasetInformation.Parametersource parametersource = DatasetInformation.Parametersource.Forced;

    [Header("Export settings")]
    [Tooltip("Location where the exported datasets are saved.")]
    public string outputPath = "";
    [Tooltip("The scene id")]
    public int sceneId = 1;
    [Tooltip("Start id of first generated image.")]
    public int startFileCounter = 0;
    [Tooltip("Number of samples to generate (-1 for indefinite), including the ones before Start File Counter: a resumed dataset ends at this number. " +
             "When Start File Counter is higher than this number, this many samples are made from there.")]
    public int numberOfImages = -1;

    [Header("Render settings")]
    [Tooltip("Resolution of generated images.")]
    public Vector2Int resolution = new Vector2Int(1024, 1024);
    [Tooltip("Stop simumation time when rendering.")]
    public bool stopSimulationTimeCompletly = true;
    [Tooltip("Number of intermediate frames that are renderd before saving the image.")]
    public int numRenderFrames = 50;
    [Tooltip("Number of frames that the scene is renderd on a lower resolution to let newly spawned objects settle.")]
    public int numPhysicsFrames = 50;
    [Tooltip("Render every image twice: first without defects, then with defects (time is stopped for both). " +
             "Exporters also get the render without defects, e.g. to check which defects are visible. Doubles the render time.")]
    [FormerlySerializedAs("renderWithoutDefects")]
    public bool splitDefectRendering = false;
    [Tooltip("Render in HDR: a half float render target and no tonemapping, so the images hold the exposed, linear scene values " +
             "(above 1 in highlights). Only the exr output extension keeps these values: png and jpg clip them at 1.")]
    public bool renderHDR = false;

    [Header("Update intervals")]
    [Tooltip("Update the randomizers on different intervals, counted per image (file counter).")]
    public bool separateUpdates = false;
    [Tooltip("Intervals to update the randomizers (only with Separate Updates).")]
    public MainRandomizerData.RandomizerUpdateIntervals[] updateIntervals = new MainRandomizerData.RandomizerUpdateIntervals[0];//a dictionary would be better but the unity editor doesnt support this

    [Header("Unit settings")]
    [Tooltip("With which value the unity units need to be multiplied to get mm.")]
    [Range(0.001f, 10)]
    public float mmToUnityDistanceScale = 0.01f;

}
