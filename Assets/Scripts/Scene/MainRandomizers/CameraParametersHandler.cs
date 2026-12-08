using UnityEngine;

// Sets the intrinsic parameters of the main camera (focal length, lens shift, sensor size).
// Camera positioning is handled separately by the view randomizers.
[AddComponentMenu("Cad2Render/Camera Parameters Handler")]
public class CameraParametersHandler : RandomizerInterface
{
    public CameraParametersData dataset;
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
    private Matrix4x4 cameraMatrix;
    private bool warnedSensorHeight = false;

    public void Start()
    {
        if (!checkSettings())
            return;
        randomizerType = MainRandomizerData.RandomizerTypes.View;
        this.LinkGui();
        mainCamera.gateFit = Camera.GateFitMode.None;

        cameraMatrix = dataset.cameraMatrix;
        if (dataset.useCameraMatrix)
            SetCameraProperties();
    }

    private void SetCameraProperties()
    {
        float Fx = cameraMatrix[0, 0];
        float Fy = cameraMatrix[1, 1];
        float Cx = cameraMatrix[0, 2];
        float Cy = cameraMatrix[1, 2];

        mainCamera.usePhysicalProperties = true;
        float width = (float)mainCamera.pixelWidth;
        float height = (float)mainCamera.pixelHeight;

        // the sensor width of the settings, otherwise the one of the camera
        Vector2 sensorSize = mainCamera.sensorSize;
        if (dataset.sensorSize.x > 0)
            sensorSize.x = dataset.sensorSize.x;

        float f = Fx * sensorSize.x / width;
        // the sensor height that gives Fy (gate fit None: the vertical focal length follows the sensor height, not Fx)
        if (Fy > 0)
        {
            float sensorHeight = f * height / Fy;
            if (dataset.sensorSize.y > 0 && !warnedSensorHeight && Mathf.Abs(dataset.sensorSize.y - sensorHeight) > 0.01f * sensorHeight)
            {
                Debug.LogWarning($"Camera parameters: the sensor height of the settings ({dataset.sensorSize.y} mm) is not used, {sensorHeight:F3} mm gives Fy of the camera matrix.", this);
                warnedSensorHeight = true;
            }
            sensorSize.y = sensorHeight;
        }
        else if (dataset.sensorSize.y > 0)
            sensorSize.y = dataset.sensorSize.y;
        float shiftX = -(Cx - width / 2.0f) / width;
        float shiftY = (Cy - height / 2.0f) / height;

        mainCamera.focalLength = f;                            // in mm, ax = f * mx, ay = f * my
        mainCamera.lensShift = new Vector2(shiftX, shiftY);    // W/2,H/w for (0,0), 1.0 shift in full W/H in image plane
        mainCamera.sensorSize = sensorSize;
    }

    protected override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator)
    {
        if (!dataset.importFromSceneIterator)
            return;

        if (sceneIterator == null)
        {
            Debug.LogWarning("Import camera parameters from scene iterator is enabled but the scene iterator == null");
            return;
        }

        var projMat = sceneIterator.GetPose().projMat;
        cameraMatrix[0, 0] = projMat[0, 0];
        cameraMatrix[0, 2] = projMat[0, 2];
        cameraMatrix[1, 1] = projMat[1, 1];
        cameraMatrix[1, 2] = projMat[1, 2];
        SetCameraProperties();
        resetFrameAccumulation();
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
