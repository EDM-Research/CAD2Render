using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using MyResourceManager = Assets.Scripts.io.MyResourceManager;


[AddComponentMenu("Cad2Render/Object Randomize Handler")]
[RequireComponent(typeof(Collider))]
public class ObjectRandomizeHandler : RandomizerInterface
{
    public ObjectRandomizeData objectData;
    [InspectorButton("TriggerCloneClicked1")]
    public bool cloneObjectDataset;
    private void TriggerCloneClicked1()
    {
        CloneDataset(ref objectData);
    }


    private RandomNumberGenerator rng;

    private GameObject[] models = new GameObject[0];
    private List<GameObject> submodels = new List<GameObject>();
    private bool modelsLoaded = false;

    private List<GameObject> instantiatedModels = new List<GameObject>();
    private List<GameObject> instantiatedSubModels = new List<GameObject>();
    // material randomizer on the same GameObject: randomizes the spawned objects. This randomizer disables it (so the main
    // randomizer doesn't call it) and passes the Object and material phases on to it.
    private MaterialRandomizeHandler materialRandomizeHandler;

    public void Start()
    {
        if (!checkSettings())
            return;
        randomizerType = MainRandomizerData.RandomizerTypes.Object;
        LinkGui();
        loadModels();

        Collider spawnZoneCollider = GetComponent<Collider>();
        if (spawnZoneCollider)
            spawnZoneCollider.isTrigger = true;

        if (TryGetComponent<MaterialRandomizeHandler>(out materialRandomizeHandler))
        {
            if (materialRandomizeHandler.enabled)
            {
                materialRandomizeHandler.enabled = false; // the main randomizer skips it, this randomizer calls it
                var objects = spawnedObjects;
                materialRandomizeHandler.initialize(ref objects);
            }
            else
                materialRandomizeHandler = null; // switched off in the scene: not used
        }
    }

    // Loads the model prefabs once. Also called by getExportModelNames, which can run before Start.
    private void loadModels()
    {
        if (modelsLoaded)
            return;
        modelsLoaded = true;

        models = MyResourceManager.LoadAll<GameObject>(objectData.modelsPath);
        if (objectData.seperateSubmodels)
        {
            foreach (GameObject model in models)
                foreach (Transform modelTransform in model.transform)
                    submodels.Add(modelTransform.gameObject);
        }

        if (models.Length == 0)
            Debug.LogWarning("No models found in " + objectData.modelsPath);
    }

    // the spawned instances keep the name of their prefab (see SpawnModel), with separate submodels the submodels are exported
    public override IEnumerable<string> getExportModelNames()
    {
        if (objectData == null)
            return Enumerable.Empty<string>();
        loadModels();
        return objectData.seperateSubmodels ? submodels.Select(model => model.name) : models.Select(model => model.name);
    }

    // the objects the linked material randomizer works on
    private List<GameObject> spawnedObjects { get { return objectData.seperateSubmodels ? instantiatedSubModels : instantiatedModels; } }

    // also the dataset of the material randomizer this randomizer calls (that one is disabled, see Start)
    public override ScriptableObject[] getDataset()
    {
        var datasets = new List<ScriptableObject> { objectData };
        if (materialRandomizeHandler != null)
            datasets.AddRange(materialRandomizeHandler.getDataset());
        return datasets.ToArray();
    }

    // Object phase: respawn the objects (Randomize below), then the instance step of the material randomizer on them
    // (false colors, export tag, missing part decisions...). The material phases go to the material randomizer.
    public override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator, MainRandomizerData.RandomizerTypes phase)
    {
        base.Randomize(ref rng, sceneIterator, phase);
        if (materialRandomizeHandler != null && (phase == MainRandomizerData.RandomizerTypes.Object
            || phase == MainRandomizerData.RandomizerTypes.MaterialBase || phase == MainRandomizerData.RandomizerTypes.MaterialDefect))
            materialRandomizeHandler.Randomize(ref rng, sceneIterator, phase);
    }

    // respawn the objects
    protected override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator)
    {
        this.rng = rng;

        DestroyModels();
        CreateModels(sceneIterator);

        // prefab materials until the material randomizer gives them new ones
        if (materialRandomizeHandler != null)
            materialRandomizeHandler.clearActiveTextures();

        resetFrameAccumulation();
    }


    public GameObject FindModel(SceneIteratorInterface.C2RModel modelInfo)
    {
        // BOP naming convention, unless the dataset has its own names (model_id.json, not part of the BOP format)
        string name = string.Format("obj_{0:000000}", modelInfo.obj_id);
        if (!string.IsNullOrEmpty(modelInfo.obj_name))
            name = modelInfo.obj_name;
        foreach (GameObject model in models)
        {
            //Debug.Log(model.name);
            if (model.name == name)
                return model;
        }
        Debug.LogWarning("Model with name " + name + " not found.");
        return null;

    }
    // Destroy only removes the object at the end of the frame: deactivate it first, so the export of the same frame
    // (numPhysicsFrames = 0, render start in the frame of the new scene) does not find it with FindGameObjectsWithTag
    private void DestroyModels()
    {
        foreach (GameObject model in instantiatedModels)
        {
            if (model == null)
                continue;
            model.SetActive(false);
            Destroy(model);
        }
        instantiatedSubModels.Clear();
        instantiatedModels.Clear();
    }
    private void CreateModels(SceneIteratorInterface sceneIterator)
    {
        bool onlyConsumeRNG = false;
        if (sceneIterator != null && objectData.importFromSceneIterator != ObjectRandomizeData.SceneIteratorImportType.NoImport)
        {
            List<SceneIteratorInterface.C2RModel> bopModels = sceneIterator.GetPose().models;
            for (int i = 0; i < bopModels.Count; ++i)
            {
                GameObject model = FindModel(bopModels[i]);
                if (model != null)
                {
                    if (objectData.importFromSceneIterator == ObjectRandomizeData.SceneIteratorImportType.ModelAndPose)
                        SpawnModelAtExactPosition(model, i, bopModels[i].localToWorld.GetTranslation(), bopModels[i].localToWorld.GetRotation());
                    else // objectData.importFromSceneIterator == ObjectRandomizeData.SceneIteratorImportType.ModelOnly
                        SpawnModel(model, i);
                }
            }
            onlyConsumeRNG = true;
        }
        
        if (objectData.uniqueObjects)
        {
            for (int i = 0; i < models.Length; ++i)
            {
                GameObject model = models[i];
                SpawnModel(model, i, onlyConsumeRNG);
            }
        }
        else
        {
            for (int i = 0; i < objectData.numRandomObjects; ++i)
            {
                if (models.Length > 0)
                {
                    GameObject model = models[rng.IntRange(0, models.Length)];
                    SpawnModel(model, i, onlyConsumeRNG);
                }
                else
                {
                    Debug.LogError("Spawning objects but no models are loaded. Check the model path in the dataset file");
                    break;
                }
            }
        }
    }

    private void SpawnModelAtExactPosition(GameObject model, int index, Vector3 spawnPosition, Quaternion spawnRotation)
    {
        GameObject clone = createInstance(model, spawnPosition, spawnRotation);
        clone.name = model.name;
        instantiatedModels.Add(clone);

        foreach (Transform childTransform in clone.transform)
            instantiatedSubModels.Add(childTransform.gameObject);
    }
    private void SpawnModel(GameObject model, int index, bool onlyConsumeRNG = false)
    {
        Vector3 spawnPosition;

        if (objectData.randomModelTranslations)
            spawnPosition = model.transform.position + RandomPointInSpawnZone();
        else
            spawnPosition = model.transform.position;


        Quaternion spawnRotation;
        if (objectData.randomModelRotations)
            spawnRotation = rng.Rotation();
        else
            spawnRotation = model.transform.rotation;
        if (objectData.randomRotationOffset)
        {
            float angle = rng.Range(-objectData.randomRotationOffsetValue, objectData.randomRotationOffsetValue);
            Vector3 axis = objectData.randomRotationAxis != Vector3.zero ? objectData.randomRotationAxis : Vector3.forward;
            spawnRotation *= Quaternion.AngleAxis(angle, axis);
        }

        GameObject clone = createInstance(model, spawnPosition, spawnRotation);
        if (clone == null)
            return;//spawning failed
        clone.name = model.name;

        if (objectData.randomSubModelTranslation)
        {
            Transform childTrans = clone.transform.Find(objectData.subModelName);
            if (childTrans != null)
            {
                childTrans.position = childTrans.position + GeometryUtils.convertMmToUnity(new Vector3(rng.Range(-objectData.subModelOffset.x, objectData.subModelOffset.x),
                                                                        rng.Range(-objectData.subModelOffset.y, objectData.subModelOffset.y),
                                                                        rng.Range(-objectData.subModelOffset.z, objectData.subModelOffset.z)));
            }
            else
            {
                Debug.Log("Could not find submodel with name" + objectData.subModelName);
            }
        }

        if (onlyConsumeRNG)
        {
            clone.SetActive(false); // see DestroyModels
            Destroy(clone);
            return;
        }
        instantiatedModels.Add(clone);
        foreach (Transform childTransform in clone.transform)
            instantiatedSubModels.Add(childTransform.gameObject);
    }

    private Vector3 RandomPointInSpawnZone(float scale = 1.0f)
    {
        Collider spawnZoneCollider = GetComponent<Collider>();
        if (!spawnZoneCollider)
            Debug.LogError("No Collider component on object randomizer");

        return spawnZoneCollider.bounds.center + new Vector3(
            (rng.Next() - 0.5f) * (spawnZoneCollider.bounds.size.x * scale),
            (rng.Next() - 0.5f) * spawnZoneCollider.bounds.size.y,
            (rng.Next() - 0.5f) * (spawnZoneCollider.bounds.size.z * scale)
        );
    }

    private GameObject createInstance(GameObject prefab, Vector3 spawnPosition, Quaternion spawnRotation)
    {
        GameObject spawnObject = Instantiate(prefab, spawnPosition, spawnRotation);

        if (!objectData.avoidCollisions || objectData.importFromSceneIterator == ObjectRandomizeData.SceneIteratorImportType.ModelAndPose)
            return spawnObject;

        Collider[] colliders = spawnObject.GetComponentsInChildren<Collider>();
        //int layerMask = LayerMask.GetMask("Prefabs");
        bool intersects = CheckIntersection(colliders);
        int fails = 0;
        while (intersects)
        {
            spawnObject.transform.position = prefab.transform.position + RandomPointInSpawnZone();
            intersects = CheckIntersection(colliders);
            fails++;
            if (fails >= 10)
            {
                DestroyImmediate(spawnObject);
                Debug.LogWarning(prefab.name + " is not spawned: no position without collisions found in " + fails + " tries.", this);
                return null;
            }
        }
        return spawnObject;
    }

    private bool CheckIntersection(Collider[] colliders)
    {
        // collider.bounds only follows a moved transform after a sync (Auto Sync Transforms is off)
        Physics.SyncTransforms();

        bool intersects = false;
        foreach (var collider in colliders)
        {
            foreach (GameObject other in instantiatedModels)
            {
                foreach (Collider other_collider in other.GetComponentsInChildren<Collider>())
                {
                    if (collider.bounds.Intersects(other_collider.bounds))
                    {
                        intersects = true;
                        break;
                    }
                }
            }
        }
        return intersects;
    }
}
