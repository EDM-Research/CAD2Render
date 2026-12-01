using System.Collections.Generic;
using System.Data;
using UnityEngine;
using UnityEngine.UIElements;
using static UnityEditor.Progress;

public class GUIManager : MonoBehaviour
{

    UIDocument UIDoc;
    Button recordButton;
    Label imageCounterLabel;
    Image mainDisplay;

    MainExporter exporter;
    MainRandomizer randomizer;

    private void Awake()
    {
        exporter = GameObject.FindGameObjectWithTag("Exporter").GetComponent<MainExporter>();
        randomizer = GameObject.FindGameObjectWithTag("Generator").GetComponent<MainRandomizer>();

        UIDoc = GetComponent<UIDocument>();
        if (!UIDoc)
        {
            Debug.LogWarning("UIDocument not found in the GUI while linking buttons");
            return;
        }
        UIDoc.panelSettings.clearColor = true;


        mainDisplay = new Image();
        mainDisplay.AddToClassList("mainImageDisplay");
        UIDoc.rootVisualElement.Q<VisualElement>("RenderDisplay").Add(mainDisplay);
    }

    public void Start()
    {
        exporter.endOfDatasetGeneration += updateFileCounter;


        recordButton = UIDoc.rootVisualElement.Q<Button>("RecordButton");
        recordButton.RegisterCallback<ClickEvent>(ev => recordButtonClicked());
        updateRecordButton();
        exporter.endOfDatasetGeneration += updateRecordButton;

        imageCounterLabel = UIDoc.rootVisualElement.Q<Label>("ImageCounter");
        updateFileCounter();
        exporter.renderEnd += updateFileCounter;

        linkPhaseToggles();
        beginUpdateToggle = UIDoc.rootVisualElement.Q<Toggle>("BeginUpdate");
        endUpdateToggle = UIDoc.rootVisualElement.Q<Toggle>("EndUpdate");
        UIDoc.rootVisualElement.Q<Button>("RandomizeAll").RegisterCallback<ClickEvent>(ev => randomizeClicked());

        linkTextures();
    }

    // checked (or missing in the GUI): beginUpdate before / endUpdate after the phases of the Randomize button
    Toggle beginUpdateToggle;
    Toggle endUpdateToggle;

    private void randomizeClicked()
    {
        if (beginUpdateToggle == null || beginUpdateToggle.value)
            randomizer.beginUpdate();
        exporter.runRandomizePhases(checkedPhases());
        if (endUpdateToggle == null || endUpdateToggle.value)
            randomizer.endUpdate();
    }

    // one checkbox per phase, named Phase_<phase> in the GUI
    private Dictionary<MainRandomizerData.RandomizerTypes, Toggle> phaseToggles = new Dictionary<MainRandomizerData.RandomizerTypes, Toggle>();

    private void linkPhaseToggles()
    {
        foreach (var phase in MainExporter.phases)
        {
            var toggle = UIDoc.rootVisualElement.Q<Toggle>("Phase_" + phase);
            if (toggle != null)
                phaseToggles[phase] = toggle;
            else
                Debug.LogWarning("No checkbox Phase_" + phase + " in the GUI, the phase always runs with the Randomize button");
        }
    }

    // phases without a checkbox always run
    private List<MainRandomizerData.RandomizerTypes> checkedPhases()
    {
        var phases = new List<MainRandomizerData.RandomizerTypes>();
        foreach (var phase in MainExporter.phases)
        {
            Toggle toggle;
            if (!phaseToggles.TryGetValue(phase, out toggle) || toggle.value)
                phases.Add(phase);
        }
        return phases;
    }

    private void linkTextures()
    {
        var PreviewList = UIDoc.rootVisualElement.Q<ScrollView>("PreviewList");

        foreach (var pass in exporter.exporters)
        {
            foreach(var titleTexturePair in pass.getTextureOutputs())
            {
                if (titleTexturePair.Item2 == null)
                    continue;
                var image = new Image();
                image.scaleMode = ScaleMode.ScaleToFit;
                image.image = titleTexturePair.Item2;
                if(mainDisplay.image == null)
                    mainDisplay.image = titleTexturePair.Item2;
                image.AddToClassList("previewImage");
                float aspectRatio = (float)titleTexturePair.Item2.height / (float)titleTexturePair.Item2.width;
                image.RegisterCallback<GeometryChangedEvent>(evt =>
                    image.style.height = image.resolvedStyle.width * aspectRatio);

                var button = new Button();
                button.text = titleTexturePair.Item1;
                button.AddToClassList("previewButton");
                button.RegisterCallback<ClickEvent>(ev => mainDisplay.image = titleTexturePair.Item2);

                var outputPreview = new VisualElement();
                outputPreview.AddToClassList("previewListElement");
                outputPreview.Add(image);
                outputPreview.Add(button);
                PreviewList.Add(outputPreview);
            }
        }

    }

    private void OnDestroy()
    {
        UIDoc.panelSettings.clearColor = false;
    }

    public void recordButtonClicked()
    {
        exporter.capturing = !exporter.capturing;
        updateRecordButton();
    }

    public void updateRecordButton()
    {
        if (recordButton == null)
            return;
        recordButton.text = exporter.capturing ? "Stop recording" : "Start recording";
        recordButton.AddToClassList(exporter.capturing ? "RecordButton_Recording" : "RecordButton_NotRecording");
        recordButton.RemoveFromClassList(!exporter.capturing ? "RecordButton_Recording" : "RecordButton_NotRecording");
    }

    public void updateFileCounter()
    {
        if (imageCounterLabel == null)
            return;
        imageCounterLabel.text = $"Counter:\n{exporter.fileCounter}";
    }
}
