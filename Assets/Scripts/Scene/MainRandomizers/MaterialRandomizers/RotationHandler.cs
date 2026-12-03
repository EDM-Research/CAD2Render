using System.Collections.Generic;
using System.Linq;
using UnityEngine;



[AddComponentMenu("Cad2Render/MaterialRandomizers/Rotation")]
public class RotationHandler : MaterialRandomizerInterface
{
    // the rotation of every object before its first random rotation: each rotation starts from there
    private readonly Dictionary<Transform, Quaternion> baseRotations = new Dictionary<Transform, Quaternion>();

    public RotationData dataset;
    [InspectorButton("TriggerCloneClicked")]
    public bool clone;
    private void TriggerCloneClicked()
    {
        RandomizerInterface.CloneDataset(ref dataset);
    }


    // Once per object when it is (re)spawned: the instance, or the object of this component when it is inside a prefab
    public override void RandomizeSingleInstance(GameObject instance, ref RandomNumberGenerator rng)
    {
        Transform target = instance.transform;
        foreach (var destroyed in baseRotations.Keys.Where(key => key == null).ToList())
            baseRotations.Remove(destroyed);
        if (!baseRotations.TryGetValue(target, out Quaternion baseRotation))
            baseRotations[target] = baseRotation = target.localRotation;

        Quaternion rotation = Quaternion.Euler(rng.Angle(dataset.rotation_X.x, dataset.rotation_X.y),
                                               rng.Angle(dataset.rotation_Y.x, dataset.rotation_Y.y),
                                               rng.Angle(dataset.rotation_Z.x, dataset.rotation_Z.y));
        target.localRotation = baseRotation * rotation;
    }

    public override ScriptableObject[] getDataset()
    {
        return new ScriptableObject[] { dataset };
    }
}
