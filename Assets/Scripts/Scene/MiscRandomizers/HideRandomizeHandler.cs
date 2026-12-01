using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class HideRandomizeHandler : RandomizerInterface
{
    
    public void Start()
    {
        randomizerType = MainRandomizerData.RandomizerTypes.Object;
        //this.LinkGui("ObjectRandomizerList");
    }
    public float hideChance = 0.5f;

    protected override void Randomize(ref RandomNumberGenerator rng, SceneIteratorInterface sceneIterator)
    {
        this.gameObject.SetActive(rng.Next() > hideChance);
        resetFrameAccumulation();
    }

}
