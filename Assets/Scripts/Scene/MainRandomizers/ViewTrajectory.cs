using UnityEngine;

// Moves the camera along a fixed list of poses (ViewTrajectoryData), one pose per View update
[AddComponentMenu("Cad2Render/View Trajectory")]
public class ViewTrajectory : RandomizerInterface
{
    public ViewTrajectoryData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }

    private Camera _camera;
    private Camera mainCamera
    {
        get
        {
            if (!_camera)
            {
                _camera = Camera.main;
            }
            return _camera;
        }
    }

    private int index = 0;

    public void Start()
    {
        randomizerType = MainRandomizerData.RandomizerTypes.View;
        this.LinkGui();
    }

    protected override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator)
    {
        if (dataset == null || dataset.viewPoints.Count == 0)
        {
            Debug.LogWarning("ViewTrajectory on " + name + ": no dataset or no view points, the camera is not moved", this);
            return;
        }
        var viewPoint = dataset.viewPoints[index % dataset.viewPoints.Count];
        index++;

        mainCamera.transform.position = viewPoint.position;
        if (viewPoint.viewDirection != Vector3.zero)
            mainCamera.transform.rotation = Quaternion.LookRotation(viewPoint.viewDirection, dataset.up);
        resetFrameAccumulation();
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
