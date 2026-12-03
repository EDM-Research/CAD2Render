using System.Collections.Generic;
using UnityEngine;

// Bends the bones of a skinned mesh (e.g. a cable) along a random cubic bezier curve from the first to the last bone.
[RequireComponent(typeof(SkinnedMeshRenderer))]
public class ArmatureSplineRandomizer : MaterialRandomizerInterface
{
    protected override void RandomizeMaterialBase(MaterialTextures textures, ref RandomNumberGenerator rng)
    {
        return;
    }

    [Tooltip("Offset of the two middle control points from the straight line, as a part of the length of the chain.")]
    [Range(0f, 0.5f)] public float offsetScale = 0.25f;

    // the local rotations of the bones before the first bend: every bend starts from the rest pose, so bends don't add up
    private readonly Dictionary<SkinnedMeshRenderer, Quaternion[]> restRotations = new Dictionary<SkinnedMeshRenderer, Quaternion[]>();

    public override void RandomizeSingleInstance(GameObject instance, ref RandomNumberGenerator rng)
    {
        var skinnedMesh = instance.GetComponentInChildren<SkinnedMeshRenderer>();
        if (skinnedMesh == null || skinnedMesh.bones == null || skinnedMesh.bones.Length < 2)
            return; // nothing to bend
        var bones = skinnedMesh.bones;

        if (!restRotations.TryGetValue(skinnedMesh, out Quaternion[] rest) || rest.Length != bones.Length)
        {
            rest = new Quaternion[bones.Length];
            for (int i = 0; i < bones.Length; i++)
                rest[i] = bones[i].localRotation;
            restRotations[skinnedMesh] = rest;
        }
        for (int i = 0; i < bones.Length; i++)
            bones[i].localRotation = rest[i];

        Vector3 p0 = bones[0].position;
        Vector3 p3 = bones[bones.Length - 1].position;
        Vector3 dir = p3 - p0;
        float length = dir.magnitude;
        if (length <= 0)
            return;
        dir /= length;

        // control points on the line, moved perpendicular to it (seeded random numbers)
        Vector3 p1 = p0 + dir * (length / 3f) + perpendicular(rng.OnUnitSphere(), dir) * length * offsetScale;
        Vector3 p2 = p0 + dir * (2f * length / 3f) + perpendicular(rng.OnUnitSphere(), dir) * length * offsetScale;

        // turn every bone from its rest direction (to the next bone) to the direction of the curve, from the root to the tip:
        // a child moves with its parent, so its rest direction is measured after the parent has turned
        for (int i = 0; i < bones.Length - 1; i++)
        {
            float t = (float)i / (bones.Length - 1);
            Vector3 restDirection = bones[i + 1].position - bones[i].position;
            Vector3 tangent = BezierTangent(t, p0, p1, p2, p3);
            if (restDirection.sqrMagnitude <= 0 || tangent.sqrMagnitude <= 0)
                continue;
            bones[i].rotation = Quaternion.FromToRotation(restDirection, tangent) * bones[i].rotation;
        }
    }

    // the part of v perpendicular to dir (unit vector)
    private static Vector3 perpendicular(Vector3 v, Vector3 dir)
    {
        return v - dir * Vector3.Dot(v, dir);
    }

    // derivative of the cubic bezier curve p0 (t = 0) .. p3 (t = 1)
    private static Vector3 BezierTangent(float t, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
    {
        float u = 1f - t;
        return 3f * (u * u * (p1 - p0) + 2f * u * t * (p2 - p1) + t * t * (p3 - p2));
    }
}
