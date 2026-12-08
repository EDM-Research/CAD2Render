using Assets.Scripts.io;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

public abstract class RandomizerInterface : MonoBehaviour
{
    // Called by the main randomizer for a phase (an update type, chosen by the main exporter). By default it randomizes
    // in the phase of its own type. Override for other behaviour, e.g. randomizers that take part in several phases.
    public virtual void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator, MainRandomizerData.RandomizerTypes phase)
    {
        if (phase == randomizerType)
            Randomize(ref rng, sceneIterator);
    }

    // The randomization of this randomizer
    protected abstract void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator);

    [Obsolete("exports are now selected by using the ExportInstanceInfo tag")]
    public virtual List<GameObject> getExportObjects() { return new List<GameObject>(); }
    // All settings assets this randomizer uses (entries can be null), written to the metadata of the exported dataset
    public virtual ScriptableObject[] getDataset() { return new ScriptableObject[0]; }
    // The first settings asset of getDataset is the randomizer's own: without it the randomizer can't run. Then it logs an
    // error, switches itself off and returns false.
    public bool checkSettings()
    {
        ScriptableObject[] settings = getDataset();
        if (settings.Length == 0 || settings[0] != null)
            return true;
        Debug.LogError($"{GetType().Name} on '{name}': no settings asset is linked, it is switched off.", this);
        enabled = false;
        return false;
    }
    // Names of the objects this randomizer can spawn for export, known before the first image. Exporters use them to give
    // every model a fixed id, independent of the order in which the models appear (see BOPDatasetExporter.registerExportModels).
    public virtual IEnumerable<string> getExportModelNames() { yield break; }
    public bool addRandomizeButton = true;

    protected MainRandomizerData.RandomizerTypes randomizerType = MainRandomizerData.RandomizerTypes.Default;

    protected void resetFrameAccumulation()
    {
        HDRenderPipeline renderPipeline = RenderPipelineManager.currentPipeline as HDRenderPipeline;
        if (renderPipeline != null)
        {
            renderPipeline.ResetPathTracing();
        }
    }

    // Smaller buttons under the button of this randomizer in the GUI, each runs one phase. Override to add them.
    protected virtual (string text, string tooltip, MainRandomizerData.RandomizerTypes phase)[] guiPhaseButtons()
    {
        return new (string text, string tooltip, MainRandomizerData.RandomizerTypes phase)[0];
    }

    protected void LinkGui()
    {
        string listName = "";
        switch (this.randomizerType)
        {

            case MainRandomizerData.RandomizerTypes.View:
                listName = "ViewRandomizerList";
                break;
            case MainRandomizerData.RandomizerTypes.Object:
                listName = "ObjectRandomizerList";
                break;
            case MainRandomizerData.RandomizerTypes.Light:
                listName = "LightRandomizerList";
                break;
            case MainRandomizerData.RandomizerTypes.Material:
                listName = "MaterialRandomizerList";
                break;

            case MainRandomizerData.RandomizerTypes.Default:
            default:
                listName = "ViewRandomizerList";//misc randomizers are placed in view cause its the less crouded list.
                break;
        }

        if (!addRandomizeButton)
            return;
        var GUI = GameObject.FindGameObjectWithTag("GUI");
        if (!GUI)
        {
            Debug.LogWarning("GUI not found while linking buttons");
            return;
        }
        var UIDoc = GUI.GetComponent<UIDocument>();
        if (!UIDoc)
        {
            Debug.LogWarning("UIDocument not found in the GUI while linking buttons");
            return;
        }
        ScrollView buttonList = UIDoc.rootVisualElement.Q<ScrollView>(listName);
        if (buttonList ==  null)
        {
            Debug.LogWarning(listName + " not found in the GUI while linking buttons");
            return;
        }

        Button button = new Button();
        button.text = this.name;
        RandomNumberGenerator rng = new RandomNumberGenerator((int)System.DateTime.Now.Ticks);
        button.RegisterCallback<ClickEvent>(ev =>
        {
            // the phase of its own type (the material randomizers: new materials and defects)
            if (checkSettings())
                Randomize(ref rng, null, randomizerType);
        });

        var phaseButtons = guiPhaseButtons();
        if (phaseButtons.Length == 0)
        {
            buttonList.Add(button);
            return;
        }

        // the button, with a second row of smaller phase buttons under it
        var group = new VisualElement();
        group.AddToClassList("randomizerButtonGroup");
        group.Add(button);
        var row = new VisualElement();
        row.AddToClassList("randomizerPhaseButtons");
        group.Add(row);
        foreach (var phaseButtonInfo in phaseButtons)
        {
            var phase = phaseButtonInfo.phase;
            var phaseButton = new Button();
            phaseButton.text = phaseButtonInfo.text;
            phaseButton.tooltip = phaseButtonInfo.tooltip;
            phaseButton.AddToClassList("randomizerPhaseButton");
            phaseButton.RegisterCallback<ClickEvent>(ev => { if (checkSettings()) Randomize(ref rng, null, phase); });
            row.Add(phaseButton);
        }
        buttonList.Add(group);
    }

    // Copies the linked dataset, or makes one with the default values when none is linked. Saved next to the scene.
    public static void CloneDataset<T>(ref T dataset) where T : ScriptableObject
    {
        T newDataset = dataset != null ? Instantiate(dataset) : ScriptableObject.CreateInstance<T>();
        string name = dataset != null ? dataset.name : typeof(T).Name;

        var result = Regex.Match(name, @"\d+$", RegexOptions.RightToLeft);
        string baseName = result.Length == 0 ? name + "_" : name.Substring(0, name.Length - result.Value.Length);
        int number = result.Length == 0 ? 1 : Int32.Parse(result.Value) + 1;

        // a scene that was never saved has no path
        string scenePath = SceneManager.GetActiveScene().path;
        string folder = (string.IsNullOrEmpty(scenePath) ? "Assets" : Path.GetDirectoryName(scenePath)) + "/";

        // first free number: CreateAsset replaces an existing asset without a warning
        while (File.Exists(folder + baseName + number + ".asset"))
            ++number;

        newDataset.name = baseName + number;
        string newDatasetFile = folder + newDataset.name + ".asset";
        AssetDatabase.CreateAsset(newDataset, newDatasetFile);
        AssetDatabase.SaveAssets();
        dataset = newDataset;
    }
}
