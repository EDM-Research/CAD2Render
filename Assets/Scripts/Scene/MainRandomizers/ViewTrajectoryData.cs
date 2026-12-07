using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "Untitled View Trajectory", menuName = "Cad2Render/Camera settings/New View Trajectory Data", order = 6)]
public class ViewTrajectoryData : ScriptableObject
{
    [System.Serializable]
    public class ViewPoint
    {
        [Tooltip("Camera position in world space (unity units).")]
        public Vector3 position;
        [Tooltip("Direction the camera looks in (world space, does not need to be normalized). (0,0,0) keeps the current rotation of the camera.")]
        public Vector3 viewDirection;
    }

    [Tooltip("The camera poses, one per image in this order. After the last one it starts again at the first.")]
    public List<ViewPoint> viewPoints = new List<ViewPoint>();
    [Tooltip("Up vector of the camera, used with the view direction.")]
    public Vector3 up = Vector3.up;
}
