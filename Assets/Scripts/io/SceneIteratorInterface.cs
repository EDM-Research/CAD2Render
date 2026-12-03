using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

public abstract class SceneIteratorInterface : MonoBehaviour
{
    public struct C2RModel
    {
        public UnityEngine.Matrix4x4 localToWorld;
        public int obj_id;
        public string obj_name;
    }

    public struct C2RPose
    {
        public UnityEngine.Matrix4x4 projMat;
        public UnityEngine.Matrix4x4 worldToCam; // (misleading name) the pose of the camera: camera to world, Unity coordinates
        public List<C2RModel> models;
    }

    public event Action NewSceneLoaded;
    protected void raiseNewSceneLoaded() { NewSceneLoaded?.Invoke(); }
    public event Action LastSceneEnded;
    protected void raiseLastSceneEnded() { LastSceneEnded?.Invoke(); }
    
    
    // Number of the current scene (e.g. of its input folder), or null when the scenes are just counted. With a number,
    // the output scene id is the scene id of the export settings + this number, and the random numbers of the scene
    // start from the seed + this number, so every scene can be made again on its own.
    public virtual int? sceneNumber { get { return null; } }

    public abstract C2RPose GetPose();

    public abstract void Next();

}
