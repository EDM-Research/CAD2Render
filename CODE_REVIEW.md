# CAD2Render code review (2026-12-01)

Scope: every first-party script in the working tree (branch `ModularExport`, including uncommitted changes): `Assets/Scripts`, `Assets/Resources/Shaders`, `Assets/Editor`, `Assets/PlanetaGameLabo`, `Tools`.
Not reviewed: RayFire, Allegorithmic, SimpleJSON, `bop_toolkit_lib`, the HDRP config package and the Python venv (third party).
`MitsubaXML.cs` was not read either: it only serves the deprecated, uncalled Mitsuba exporter.

No code was changed and nothing was run in Unity.

**Evidence**
- **Confirmed**: also checked against rendered output, git history, project settings or the HDRP source.
- **Code**: follows directly from reading the code.
- **Check**: likely, but depends on Unity/GPU behaviour that needs a test.

*(unused)* = no scene, prefab or asset under `Assets` references the script right now, so the bug is dormant.

---

## Critical: wrong ground truth or lost data

| # | Where | Problem | Evidence |
|---|---|---|---|
| C1 | `utils/FalseColor.cs:90`, `io/BOP/BOPDatasetExporter.cs:331`, `VisualMaskShader.compute:38` | **[FIXED 2026-12-01, not yet re-rendered]** **Empty `mask_visib` for the 7th exported object and up.** Commit 6838de8 changed `SetColor` to `SetVector`, so the segmentation texture now holds raw colors, but the exporter still compares with `falseColor.linear`. This only matches when every channel is 0 or 1, which is true for ids 0-5 only. The test also gates `mask_defect_visib`. | Confirmed: in TemplateScene (2026-12-01) objects 7 and 8 have no visible pixels in any of the 4 images, while their full masks hold up to 59,769 px that no other object's mask covers. Objects with a defect map take another path and need a separate test. Fix: compare with the raw color, then re-test both paths. |
| C3 | `BaseSceneObjects/RandomizerInterface.cs:141` | **[FIXED 2026-12-01]** **The Clone button can overwrite an existing asset.** `AssetDatabase.CreateAsset` replaces a file at the same path, without a warning. Cloning `foo` twice destroys the edited `foo_1`. Use `GenerateUniqueAssetPath`. | Code |
| C4 | `MainRandomizer.cs:59-71`, `EnvironmentRandomizeHandler.cs:64-82`, `MainExporter.cs:287-292` | **[FIXED 2026-12-01]** **Running a scene edits your volume profile assets on disk.** `volume.profile = dataset.profile` assigns the asset itself (the getter only clones when nothing was assigned). Sky, rotation, exposure and max samples are then written to it. This contradicts the comment "the dataset asset is never changed". Assign `sharedProfile`, or instantiate first. | Confirmed: your git diff shows changed exposure, sky rotation and cubemap in `Default_ppSettings` and `Default_renderSettings`. |
| C5 | `io/FM/FMDatasetExporter.cs:139-149` | **[FIXED 2026-12-01]** **FM annotations are empty.** `child == model` compares a Transform with a GameObject, so it is always false and the base model is never exported. `SaveModel` is a struct and the return value of both `add...` methods is ignored, so `locToWorld`, `imgPos` and `occluded` are never stored. Children also get the root's name and pose. | Confirmed: `TemplateScene/fm/000001/annotations.txt` has `"models":[]`. |

## High: wrong results in normal use, or a feature that does not work

| # | Where | Problem | Evidence |
|---|---|---|---|
| H1 | `utils/MaterialTextures.cs:123`, also `UVScaleHandler.cs:30`, `ReduceDefectHandler.cs:24`, `DentGenerationHandler.cs:29`, `MaterialPropertiesExporter.cs:41` | **[FIXED 2026-12-01]** `rend.material` is always slot 0, not `materialIndex`. On a renderer that mixes Lit and LayeredLit (exactly what the Filtered randomizer creates), textures go to the wrong property: defects are annotated but not rendered. | Code |
| H2 | `RustGenerationHandler.cs:53-73`, `DefectCurveGenerationHandler.cs:52-71`, `OrangePeelGenerationHandler.cs:37-57` | **[FIXED 2026-12-01]** New mask/normal maps are set through the property block, but `_MASKMAP` / `_NORMALMAP` (or `..0-3` on LayeredLit) are only enabled when the material itself has such a texture. Without one, the normal and smoothness changes are invisible but still annotated. Orange peel then has no visible effect at all. Related TODO at `ConvertToLayeredLit.cs:36`. | Confirmed in the HDRP source |
| H3 | `ConvertToLayeredLit.cs:39-40` | **[FIXED 2026-12-01, with H2]** Returns early when the slot is already LayeredLit. From the second image on (objects that are not respawned and have no material model randomizer) the cleared property block no longer has `_BaseColor`, `_Smoothness`, `_Metallic`. LayeredLit lacks these, so later randomizers read 0 and the defect layer differs between image 1 and the rest. | Confirmed: properties absent from `LayeredLit.shader` |
| H4 | `DentGenerationHandler.cs:27-48`, `DentedNormalGenerator.compute` | **[FIXED 2026-12-01]** Dents are a defect-phase randomizer but never write the defect map, so they are missing from every defect mask. | Code |
| H5 | Color fill with `_Color`: `RustGenerationHandler:45`, `DefectCurveGenerationHandler:44`, `DentGenerationHandler:37`, `ManufacturingLinesHandler:28` | **[FIXED 2026-12-01]** Without a base map the new color map is filled with `_Color` and HDRP multiplies it by `_BaseColor` again. HDRP/Lit keeps `_Color == _BaseColor`, so the color is squared: the object gets darker only because it has a defect randomizer. Fill with white. | Confirmed: 12 of 35 public materials without a base map are affected |
| H6 | `TextureResamplerHandler.cs:29`, `TextureResampler.cs:11-32, 58-79` | **[FIXED 2026-12-01, also the 8 bit sample locations]** The resampler does not work: (a) since 90f9c2a it gets `textures.get(type)`, null unless an earlier randomizer made the map, so it does nothing; (b) otherwise input and output are the same texture; (c) the second map (e.g. normal) is sampled from the first (e.g. color); (d) the "warning sent" flag is static but the result is per instance, so only the first resampler is ever enabled. | Confirmed in git history |
| H7 | `MainExporter.cs:312` | **[FIXED 2026-12-01]** Stops at `fileCounter == numberOfImages`, but the counter starts at `startFileCounter`. Start 100 with 50 images never stops; start 100 with 150 images makes 50 instead of 150. | Code |
| H8 | `ExportDatasetInterface.cs:105-114` and all `fileID == 1` callers | **[FIXED 2026-12-01]** Appending to a missing/empty file seeks to -1 and throws, which aborts the rest of that frame's export. Happens with `startFileCounter > 0` in a new folder, and for `scene_defect_visibility.json` when image 1 had no objects or more than the maximum. | Code |
| H9 | `BOPDatasetExporter.cs:402-449` | **[FIXED 2026-12-01]** Keypoint visibility is wrong: y is top-origin but `GetPixel` is bottom-origin (wrong row); depth goes through an 8 bit texture (about 4 mm steps at 1 m) against a 0.5 mm margin; planar depth is compared with euclidean distance, so off-axis points count as hidden. `loc_t_l2m` is also in Unity units, unmirrored, and relative to the direct parent. | Code; the row order needs a quick test |
| H10 | `ObjectRandomizeHandler.cs:104-118` | **[FIXED 2026-12-01]** `obj_name` is null when the imported scene has no `model_id.json` (standard BOP, DIMO). `null != ""` is true, so the search name becomes null and nothing spawns. Use `string.IsNullOrEmpty`. | Code |
| H11 | `BOPDatasetExporter.cs:383-394`, `BOPSceneIterator.cs:121` | **[FIXED 2026-12-01, same as DIMO real_jaigo]** `cam_R_w2c` / `cam_t_w2c` contain the camera pose (camera to world), the opposite of the BOP standard. Import and export agree with each other, but other BOP tools and real BOP data do not. Your TODO notes the doubt. | Code |
| H12 | `BOPDatasetExporter.cs:155-171, 506-525` | **[Resuming FIXED 2026-12-01 with H8. Ids of separate runs and the obj_ clash FIXED 2026-12-02: `MainExporter.prepareDataset` registers the model names of all object randomizers (`RandomizerInterface.getExportModelNames`) with `registerExportModels`, after clear/resume; obj_XXXXXX names keep their number, the rest is numbered in name order after the highest id. Only objects that are not spawned by a randomizer (scene objects tagged during the randomization) still get an id in order of appearance, and a late obj_ name that collides logs a warning]** New `obj_id`s follow the order of first appearance, which is random, so the same model gets another id in another run. Resuming recreates `model_id.json` and can contradict the existing `scene_gt.json`. Can clash with `obj_000001` style names (noted in the TODO). | Code |
| H13 | `BOPExportSettings.cs:15` | **[Default FIXED 2026-12-01, choosing jpg still affects masks]** Default `outputExt` is jpg and is also used for masks and the color coded segmentation. Lossy compression corrupts the defect type values. The visibility path always writes png, so extensions are mixed. Your tracked asset uses png; new assets will not. | Code |
| H14 | `LidarScanExporter.cs:41-76`, `LidarCustomPass.cs:315` | **[FIXED 2026-12-01]** The scan arrives some frames later and `getFullPath()` is evaluated then. With a scene iterator the last scan of each scene lands in the next scene's folder. Store the path at request time. *(unused)* | Code |
| H15 | `LidarCustomPass.cs:122-131` | **[FIXED 2026-12-01]** The ray tracing scene takes every enabled renderer and ignores layers, so "missing" parts are still in the point cloud. *(unused)* | Code |
| H16 | `ObjectRandomizeHandler.cs:253-267` | **[FIXED 2026-12-01]** Avoid collisions: after moving the object `collider.bounds` is not updated (Auto Sync Transforms is off), so the retries test the old position and the object is dropped after 10 tries. Call `Physics.SyncTransforms()`. Dropped objects are not reported. | Confirmed setting; behaviour: Check |
| H17 | `MaterialPropertiesExporter.cs:68-80` | **[FIXED 2026-12-01]** The normal map is only copied when the buffer is (re)created. All later normal maps of the same size are exported as the first one. | Code |
| H18 | `MaterialPropertiesExporter.cs:110, 119-131` | Mask map, layer mask and defect mask are saved with sRGB conversion although they hold linear data. | **Confirmed 2026-12-02**: raw values in an ARGB32 linear texture (the format of all generated maps since M1) saved through `ImageSaver.Save(..., png, true)`: RGB is gamma encoded (128 → 188, 64 → 137, 26 → 90), alpha is kept (3 → 3). So metallic, AO, detail mask and the layer weights are wrong in the PNG; smoothness and the defect type (alpha) are correct. With `false` all bytes are kept. No tool in `Tools` reads these files. |
| H19 | `HideRandomizeHandler.cs:20` | **[FIXED 2026-12-01: script deleted]** Once hidden, the object is inactive and `GetComponentsInChildren` skips it, so it never comes back. *(unused)* | Code |
| H20 | `DefectMaterialIndexHandler.cs:14` | **[FIXED 2026-12-01]** Sets alpha on the FalseColor shared by the whole object: later slots and renderers become defects too, and it is never reset. Null reference without ExportParameters; no defect type registered. *(unused)* | Code |
| H21 | `FMDatasetExporter.cs:190, 223-257`, `FMExportSettings.cs:21` | **[Occlusion depth and `maxDepthDistance` default FIXED 2026-12-01, `colors.json` open]** Occlusion depth is not multiplied by the depth range. `colors.json` uses the list index instead of the actual FalseColor. `maxDepthDistance` defaults to 0, so depth saturates at 1 mm. | Code |

## Medium: wrong in specific setups, or not reproducible

| # | Where | Problem |
|---|---|---|
| M1 | `MaterialTextures.cs:79, 213-218` | **[FIXED 2026-12-01, confirmed with a format test]** The linear flag looks inverted: `type != colorMap` selects `DefaultFormat.LDR` (sRGB in your linear project) for normal, mask and layer maps. Compute shaders read/write the encoded bytes, so normal y and mask math are skewed. The defect map may rely on this: fix together with C1. **Check** |
| M2 | Rust/Curve fallback normal `(0.5, 0.5, 1, 1)` (`:67` / `:66`), Dent `(0.707, ...)` | **[FIXED 2026-12-01]** The shaders read x from alpha, so 1 is a fully tilted normal, not flat. Orange peel uses the correct `(1, 0.5, 0, 0.5)`. Hidden today by H2; appears once H2 is fixed. |
| M3 | `DrawSegmentationObjectsCustomPass.cs:69-79` | **[FIXED 2026-12-03]** One slice per frame. If `numRenderFrames` < objects + 1, `mask` and `mask_defect` silently keep slices of an earlier image. The array never shrinks. Add a warning. |
| M4 | `DrawSegmentationObjectsCustomPass.cs` + `BOPDatasetExporter.cs:325-367` | **[FIXED 2026-12-03]** `mask` / `mask_defect` slices are indexed by `objectId`; `mask_visib` and `scene_gt` by `FindGameObjectsWithTag` order, which Unity does not guarantee. Existing renders show no swaps; ids that are not 0..n-1 would break it. Sort by `objectId`. |
| M5 | `VisualMaskShader.compute:33-37` | **[FIXED 2026-12-03]** Early return for black colors leaves the previous image's defect masks in that slice. |
| M6 | `BOPDatasetExporter.cs:356`, most compute dispatches | **[FIXED 2026-12-03]** `size / 8` drops the last rows/columns when a size is not a multiple of 8. Orange peel and the visibility diff already round up. |
| M7 | `CustomShaderRenderToTexturePass.cs:61` | **[FIXED 2026-12-03]** Depth only draws the Default layer (`layerMask = 1`), segmentation draws all layers. Objects on another layer (e.g. `Prefabs`) have masks but no depth. |
| M8 | `MainExporter.cs:276` | **[FIXED 2026-12-03]** `timeScale = 10` without `captureDeltaTime`: physics depends on the real frame rate, so a seed does not reproduce a scene. |
| M9 | `MainExporter.cs:113-115` | **[FIXED 2026-12-03]** Disabled exporters also get `incrementSceneId`, without a path: error log and stray folders in `../renderings/newDataset/`. |
| M10 | `MainExporter.cs:101-106` | **[FIXED 2026-12-03]** `renderStart.Invoke()` and `endOfDatasetGeneration.Invoke()` have no null check (no enabled exporter / no GUI). After failed settings, `Update` still runs on a null dataset. |
| M11 | `MainExporter.cs:211-214` | With separate updates, resuming at an image where Object is not due gives images without objects until it is. Also, the View randomizers look up `Camera.main` lazily: if the first due image is not the first one, the camera is disabled then and the result is null. |
| M12 | `GUIManager.cs:104`, `LidarScanExporter.cs:182` | **[FIXED 2026-12-03, with M9]** Previews are built for disabled exporters too; a disabled LiDAR exporter gives a null reference and breaks the preview list. |
| M13 | `MainRandomizer.cs:71` | **[FIXED 2026-12-03: setting removed, exposure Fixed in all profiles]** `exp.active = autoCameraExposure` switches the whole Exposure override off when false, so the random `fixedExposure` of the environment randomizer then has no effect. |
| M14 | `CameraParametersHandler.cs:43-61` | **[FIXED 2026-12-03]** Fy is ignored; vertical focal length follows Fx and the sensor aspect. If they disagree the imported intrinsics are not reproduced. |
| M15 | `RandomNumberGenerator.cs:108-130` | **[FIXED 2026-12-03]** `OnUnitSphere` is not uniform (clusters at the poles) although the comment says so; `Rotation()` is not uniform either. Object poses are biased. |
| M16 | `ArmatureSplineRandomizer.cs:27-28` | **[FIXED 2026-12-03]** Uses `UnityEngine.Random`: ignores the seed. The Catmull-Rom only spans p1 to p2, not the whole cable. Null reference / division by zero without a skinned mesh or with 1 bone. |
| M17 | `BOPSceneIterator.cs:29-46, 128` | **[FIXED 2026-12-03]** Poses are converted in `Awake`, possibly before `MainExporter` sets the unit scale. Fine at 0.01 (all current assets), wrong otherwise. |
| M18 | `BOPSceneIterator.cs:66-75` | **[FIXED 2026-12-03, also the seed and output folder per scene]** An empty input folder throws in `Awake`. At the end it reloads scene 1 and raises NewSceneLoaded, creating an extra empty scene folder. `rngSeed` is computed but never used. |
| M19 | `RotationHandler.cs:23-31` | **[FIXED 2026-12-03]** Rotates its own GameObject (the spawner, when linked there) instead of the instance, and again for every material slot. |
| M20 | `MissingPartHandler.cs:43, 73, 91-98` | Layer is restored to Default whatever it was. Null reference without ExportParameters. The added child FalseColor keeps an old `objectId`. Hybrid ray tracing profiles still show missing parts in GI/reflections (path tracing profiles exclude the layer). |
| M21 | `MaterialRandomizeHandler.cs:84-87` | **[WORKING AS INTENDED 2026-12-03]** For randomizers on child objects, `RandomizeSingleInstance` runs on that child, once per spawned instance, instead of on the instance. |
| M22 | `MaterialRandomizeHandler.cs:99-146` | **[FIXED 2026-12-03]** The defect phase depends on the same renderer order as the base phase. If an object is deactivated in between (`DisableOnCollision`), all later materials get no defects. |
| M23 | `MaterialTextures.cs:22-29` | The finalizer calls the Unity API from another thread, and any instance releases the shared static texture. Render textures leak on scene change. |
| M24 | `MaterialTextures.cs:206-211` | **[WORKING AS INTENDED 2026-12-04: matches the tooltip of `generatedTextureResolution` ("the first input texture"), and all maps of an entry must share one size for the compute shaders. Note: entries are pooled, so "first" is per slot, not per material: with 0 and models with different texture sizes, a model can get the size of another model that used the slot earlier (deterministic per seed)]** With resolution 0 the first texture fixes the size of a pooled entry; later materials reuse that size. |
| M25 | `DefectTextureCCLHandler.cs:81`, `CCL.compute` | Buffers are created once for the first resolution. Non power of two sizes are not merged correctly. Labels are floats (not exact above 4096 x 4096). Up to 10,000 comparisons per pixel can hit the GPU timeout. |
| M26 | `ExportParametersHandler.cs:26-32` | **[WORKING AS INTENDED 2026-12-03]** The fallback branch takes ids from a counter that may just have been reset: duplicate ids. |
| M27 | `FalseColor.cs:29-45` | **[Resuming FIXED 2026-12-01 with H8 (`restoreDefectTypes` reads `defect_types.json`), ids of separate runs open: they follow the order in which the generators first run]** Type ids depend on registration order, so they can differ between runs. Read `defect_types.json` per folder, or make the ids fixed. |
| M28 | `ImageSaver.cs:61-69` | **[FIXED 2026-12-07: one `Save(Texture ...)`, which blits its input into the saver's own render textures. Before the fix the self blit happened to give correct results on Direct3D12 (2048x2048 test). Retested: texture asset, linear render texture and 8 bit single channel saves are byte exact]** The `Texture` overload copies into `renderTexSRGB/Lin` and then blits that texture onto itself (undefined). |
| M29 | `ImageSaver.cs:72-113` | **[FIXED 2026-12-07: exr is always written as linear float (rgb through an ARGBFloat buffer). New export setting Render HDR: half float camera target and tonemapping off (frame setting override on the main camera). Saving a HDR image as png/jpg logs a warning once per saver. Tested: exr keeps 4.0, png warns, HDRP writes values above 1 (59) without tonemapping]** RGB exr goes through an 8 bit sRGB buffer: not HDR, and gamma encoded. |
| M30 | `BOPDatasetExporterMonoColor.cs:24` | **[PARTLY FIXED 2026-12-07: mono is now luminance (Rec. 709, from linear color, sRGB encoded for png/jpg, linear float for exr) through ImageSaver.SaveLuminance and shader Hidden/Cad2Render/Luminance. Tested: red/green/blue give 0.2126/0.7152/0.0722 in exr. Still open: the duplicate folders and JSON next to the normal BOP exporter]** "Mono" is only the red channel. Used next to the normal BOP exporter, both write the same folders and JSON. *(unused)* |
| M31 | `BOPDatasetExporter.cs:485-496` | The model PLY is the first spawned instance, including its random scale or bend; other instances do not match it. |
| M32 | `BOPDatasetExporter.cs:74-83` | **[FIXED 2026-12-07: ObjectRandomizeHandler deactivates models before Destroy (DestroyModels and the rng-only clone), so FindGameObjectsWithTag no longer finds them in the same frame; numPhysicsFrames = 0 stays allowed (needed for imported poses). Tested: deactivated objects (also through the parent) drop out of ExportObjects. Not tested with a full recording]** With `numPhysicsFrames = 0` the count includes objects about to be destroyed: mask array too large, or dropped. |
| M33 | `FMDatasetExporter.cs:117, 204, 225` | Annotations append to the previous run; `camera.txt` keeps only the last frame; `colors.json` is not valid JSON; numbers use the system decimal separator. |
| M34 | `MaterialPropertiesExporter.cs:30, 126-132` | **[FIXED 2026-12-07: the Lit path uses GetCurrentLinkedTexture(MapTypes) like the layered path, so maps that were not randomized are exported from the material. ImageSaver has a private constructor and a static Get(width, height) / Get(texture) that keeps one saver per resolution (buffers made on first use, ReleaseAll in MainExporter.OnDestroy); the material exporter saves every map at its own size, 0 x 0 throws. Tested: a Lit material with only a base map gives that texture (was null); 4x4 and 32x16 maps keep their size]** Everything is resized to the first material's size (0 x 0 fails). The Lit path skips textures that were not randomized, the layered path does not. |
| M35 | `rustMapGenerator.compute:74` | **[FIXED 2026-12-07: y now has the same sign as x (tangent +y = +v, like orange peel and dent); with a positive dentModifier rust is a pit. Tested on the generated normal map: curl/divergence of the normal xy field 2.0 before (not the slope of any height field), 0.007 after]** Normal y has the opposite sign to x, while orange peel and dent use the same sign: light direction on rust is inconsistent with the others. **Check** which is right. |
| M36 | `rustMapGenerator.compute:88, 102` | **[Color FIXED 2026-12-02: uses `stepRustValue`, so no color haze while `defectCutoff` > 0.25. The mask map (metallic/smoothness) still uses `easeRustValue` and gets the haze; alpha is still forced to 1]** A zone mask value near 0.9 makes sharpness 0, a 25% rust haze everywhere. Alpha is forced to 1, so transparency is lost (the curve shader keeps it). |
| M37 | `importTextureDefectsHandler.cs:37-44` | **[FIXED 2026-12-07: switched off with an error]** Empty or unequal texture lists only warn, then throw an index error. *(unused)* |
| M38 | `UnityConvertFunctions.hlsl:14`, `NormalUnpackShader.compute:16` | **[FIXED 2026-12-01]** OpenGL blue is not `z * 0.5 + 0.5`. `.gbr` reorder does not decode BC5/DXT5nm normals. |
| M39 | `falseColorShader.shader:65` | **[FIXED 2026-12-07: depth squeezed into a thin layer at the near plane]** `renderOnTop` sets `z = 1`, not `z = w`: not on top in general, and clipped when w < 1. |
| M40 | `ViewRandomizeHandler.cs` | **[FIXED 2026-12-07: the field is removed]** `viewpointVariatons` is in the data asset but never read: the camera always moves. |
| M41 | `ColliderSpawnedViewRandomizeHandler.cs:54` | Importing a pose does not use the random numbers, unlike `ViewRandomizeHandler`, so later randomizers differ. *(unused)* |
| M42 | `ViewTrajectory.cs` | **[FIXED 2026-12-07: poses in a ViewTrajectoryData asset, View phase, accumulation reset, GUI button]** Default phase instead of View, no accumulation reset, hard coded scene positions, no GUI button. *(unused)* |
| M43 | `ProductionDayIterator.cs:142` | Writes into shared assets; a crash of the editor leaves the last drawn value behind. |
| M44 | `GitOperator.cs:133` | **[Confirmed 2026-12-02: the intent-to-add files made `git stash` fail during a branch switch]** Entering play mode runs `git add -N .` when there are changes, which edits your git index (the ` A` files in your status). It also includes large untracked files in the diff. |
| M45 | `GitOperator.cs:85` | `tag --contains` also returns later tags; `--points-at` is meant. |
| M46 | `ConvertMeshesToPrefabs.cs` | Default scale 0 gives an invisible prefab; the instance stays in the scene; only the first mesh gets a collider; "meshcollider not found" is logged when it *is* found; existing prefabs are overwritten. |
| M47 | `TaggedModelPrefabImporter.cs:141, 363` | Re-import overwrites manual prefab edits. `GetComponent() ?? AddComponent()` and `?.` are unsafe with Unity's fake null. |
| M48 | `GltfToHDRPLitConverter.cs:560, 663` | JSON is found by material name: with duplicate names all get the settings of the first. |
| M49 | `Tools/bop/calc_gt_masks.py:148` | **[REMOVED 2026-12-08: Tools folder deleted]** `main()` uses undefined variables and too few arguments: always fails. Progress condition `im_id % 99` is inverted. |
| M50 | `Tools/bop/convertAnnotationsToBOP.py:210, 278-298` | **[REMOVED 2026-12-08: Tools folder deleted]** Skipping `profiel` shifts objects against colors. RGBA colors against RGB images fail. `segmentation_tolerance` is unused. Reads `colors.txt` while the FM exporter writes `colors.json`. |
| M51 | `Tools/EDM_dataset_visualizer/visualize_train.py:19, 111` | **[REMOVED 2026-12-08: Tools folder deleted]** Scales models x100 although the exporter writes mm. `imread` gets a color conversion code as flag and shows BGR. Only jpg. |

## Low: cleanup and inconsistencies

| # | Where | Problem |
|---|---|---|
| L1 | 20+ runtime scripts | Unguarded `using UnityEditor` (also `EditorUtility`, `AssetDatabase`): a player build is impossible. Decide editor-only, or guard. |
| L2 | `MaterialPropertiesExporter.cs:1`, `LidarCustomPass.cs:10`, `ConvertToLayeredLit.cs:1` | Accidental usings: `RayFire`, `UnityEditor.VersionControl`, `System.Drawing`. The first breaks without the RayFire package. |
| L3 | `Tools/EDM_dataset_visualizer/venv` | **[REMOVED 2026-12-08: Tools folder deleted]** A complete Python venv is committed (hundreds of files). |
| L4 | `MainExportData.cs:56`, `GeometryUtils.cs` | Tooltip says unity x value = mm; the code does mm x value = unity. |
| L5 | `ImageSaver.cs:15, 24`, `FalseColor.cs:21` | **[FIXED 2026-12-08]** Three different descriptions of the defect mask encoding (id/65535, 128 + id, 255 - id). The last is current. |
| L6 | `LidarScanExporter` / FM / MaterialProperties vs BOP | File ids start at 0 vs 1, so files of one image have different numbers. |
| L7 | `MainExporter.cs:22-39` | The baking camera stays enabled and renders a full extra frame to the Game window. |
| L8 | `MainExporter.cs:113` | The first scene starts at `startFileCounter`, the next at 0. |
| L9 | `RandomizerInterface.cs:99-103` | GUI buttons pass a null scene iterator, so import randomizers fall back to random, and can be pressed while recording. |
| L10 | Clone methods | **[FIXED 2026-12-01]** No `SetDirty` / Undo on the component: the new reference may not be saved. Cloning an empty field throws. |
| L11 | `ViewRandomizeHandler.cs:52` | `up` keeps its flipped value after `randomYUp` is switched off at runtime. |
| L12 | `EnvironmentRandomizeHandler.cs`, `LightSpawnRandomizeHandler.cs`, `MaterialModelRandomizeHandler.cs`, others | **[FIXED 2026-12-08]** Missing dataset is checked in some methods, not in others (null reference). |
| L13 | `RustGenerationData.cs:25` | **[FIXED 2026-12-01]** Default 0.009 is below its own range minimum 0.0151. |
| L14 | Rust/Curve vs orange peel | **[FIXED 2026-12-01]** Detail mask fallback B = 0 vs 1: rust and curve defects hide the detail map. |
| L15 | Rust/Lines zone textures | Only refreshed when the resolution changes, not when the dataset changes. |
| L16 | `CCL.compute:80` vs other shaders | Defect threshold alpha < 0.9 vs < 0.5. |
| L17 | `DefectToLayerMask.compute:25` | Fixed 6 texel border: the visible defect extends past the annotation and depends on resolution. |
| L18 | `DefectCurveGenerator.compute:190`, `DentedNormalGenerator.compute:92`, `TextureSynthesizer.compute:97` | `normalize(0)` or division by 0 can give NaN pixels. |
| L19 | `MaterialTextures.cs:221` | `autoGenerateMips` without `useMipMap`: no mips. `backupColor == null` is never true. `releaseTextures` is obsolete. |
| L20 | `MaterialRandomizeHandler.cs:112` | `rend.materials` in the loop condition copies the array (and instantiates materials) every iteration. |
| L21 | `ConvertToLayeredLit.cs:51-68` | Changes `wrapMode` on shared texture assets (in memory). Only layer 0 gets the bent normal. |
| L22 | `ObjectRandomizeHandler.cs:25, 43, 149` | `submodels` is filled but unused. "Only consume RNG" really spawns and destroys objects. `break` only leaves the inner loop. |
| L23 | `ScaleHandler.cs:7` | `BASE_SCALE_TAG` is unused. With `applyOnInstance` off it redraws per material slot. |
| L24 | `ImageBackgroundRandomizeHandler.cs` | Plane keeps its mesh collider; sized once; `_Color` set twice; `up` and `backgroundDistance` unused. |
| L25 | `SwitchSceneHandler.cs` | Tooltip says path relative to Resources, but `LoadSceneAsync` needs a scene in the build list. As a child of the main randomizer it reloads every image. *(unused)* |
| L26 | `AnimationProgressRandomizeHandler` | No GUI button, unlike the others. |
| L27 | `ColorEncoding.cs` | Large unused parts. High ids repeat after 2197 and can be black (skipped by the mask shader). `string.GetHashCode` is not stable. |
| L28 | `SphericalCoordinates.cs` | `CartesianToSpherical` assumes radius 1 (unused); latitude/longitude names are swapped. |
| L29 | `BOPDatasetExporter.cs:406`, `FMDatasetExporter.cs:183` | Temporary textures are not destroyed (FM: one per model). |
| L30 | `DefectVisibility.cs:248-255` | `readBack` is not destroyed on a size change. |
| L31 | `LidarCustomPass.cs:464` | `Cleanup` does not dispose the acceleration structure and destroys the cameras that are only made in the constructor: re-enabling fails. |
| L32 | `CustomPass/old/*`, `DetailmapGenerator.compute`, `Depricated/*`, `ObjExporter.cs` | Dead code. `normal.cs` holds `CameraNormalDepthBake`. Mitsuba: fixed FOV 60, uses the root's first renderer for every child, decimal separator depends on the system. |
| L33 | `LineTextureGenerator.compute:13` | Walks to the left edge for every pixel: very slow at 4K (GPU timeout risk). |
| L34 | `DetailmapGenerator.compute:43-48` | Loops over spots with the scratch count; `clamp` results are ignored. |
| L35 | Pass/class comments | "Create segmentation masks" copied to the LiDAR and depth passes. |
| L36 | Naming | `Depricated`, `MitusbaExporter`, `reduceRation`, `seperateSubmodels`, lower case `importTextureDefectsHandler`, `MaskToDefectShader` vs file `maskToDefectShader`. |
| L37 | `GitVersionOnEditor.cs:230` | `.gitignore` is rewritten every run with paths that cannot match from that folder (the root `.gitignore` already covers it). |
| L38 | `GitOperatorTest.cs` | Empty test. There are no real tests in the project. |
| L39 | `Tools/Visualizations/*.py` | **[REMOVED 2026-12-08: Tools folder deleted]** Hard coded intrinsics and sizes; `shutil` only imported with `export_images`; needs `locToWorld`, which FM no longer writes (C5). |
| L40 | `Tools/blenderScripts/*.py` | **[REMOVED 2026-12-08: Tools folder deleted]** OBJ operators were removed in Blender 4; requires Cube/Light/Camera to exist; `is not 0`; loops over objects while splitting them. |
| L41 | `io/ProductionDayIterator.cs:90-124` | (was C2) **`productionImages.csv` is shifted by one image.** `Next()` assumes it runs right after a randomization, but `endUpdate()` now calls it after the image is saved. Row *n* therefore gets the defect count of image *n-1* (the first row is always 0). `nextImage = imageIndex + 1` is also one too far, so the last image of each day uses the next day's settings (e.g. Monday's). |

---

## Per script

| Script | Findings |
|---|---|
| **BaseSceneObjects** | |
| GUIManager | M12 |
| MainExportData | L1 L4 |
| MainExporter | C4 H7 M8 M9 M10 M11 L7 L8 |
| MainRandomizer | C4 M13 L1 |
| MainRandomizerData | L1 |
| RandomizerInterface | C3 L1 L9 L10 |
| **MainRandomizers** | |
| CameraParametersHandler / Data | M14 / - |
| ColliderLightSpawnRandomizeHandler / Data | L10 / - |
| ColliderSpawnedViewRandomizeHandler / Data | M11 M41 / L1 |
| EnvironmentRandomizeHandler / Data | C4 L12 / - |
| FilteredMaterialRandomizeHandler | H1 (triggers it) |
| LightSpawnRandomizeHandler / Data | L12 / - |
| MaterialRandomizeHandler / Data | M21 M22 L20 / L1 |
| MaterialRandomizerInterface | - |
| ObjectRandomizeHandler / Data | H10 H16 L22 / L1 |
| SphereLightSpawnRandomizeHandler / Data | L10 / - |
| ViewRandomizeHandler / Data | M11 M40 L11 / L1 |
| ViewTrajectory | M42 |
| **MaterialRandomizers** | |
| ArmatureSplineRandomizer | M16 |
| BentCableRandomizer | - |
| ConvertToLayeredLit | H2 H3 L1 L2 L21 |
| DefectCurveGenerationHandler / CurveDefectGenerationData | H2 H5 M2 M6 L14 / L1 |
| DefectMaskToLayerMask | M6 L17 |
| DefectMaterialIndexHandler | H20 |
| DefectTextureCCLHandler | M6 M25 |
| DentGenerationHandler / Data | H1 H4 H5 M2 M6 / - |
| ExportParametersHandler | M26 |
| HSVOffsetHandler / Data | - / L1 |
| importTextureDefectsHandler / Data | M6 M37 L36 / - |
| ManufacturingLinesHandler / Data | H5 M6 L15 / L1 |
| MaterialModelRandomizeHandler / Data | L12 / L1 |
| MissingPartHandler / Data | M20 / - |
| OrangePeelGenerationHandler / Data | H2 / - |
| ReduceDefectHandler | H1 M6 L36 |
| RotationHandler / Data | M19 / - |
| RustGenerationHandler / Data | H2 H5 M2 M6 L14 L15 / L1 L13 |
| ScaleHandler / Data / ScaleCache | L23 / - / - |
| TextureResamplerHandler / Data | H6 / L1 |
| UVScaleHandler / Data | H1 / - |
| **MiscRandomizers** | |
| AnimationProgressRandomizeHandler | L26 |
| ImageBackgroundRandomizeHandler / Data | L24 / L1 |
| SwitchSceneHandler / Data | L25 / L1 |
| **io** | |
| ExportDatasetInterface | H8 |
| SceneIteratorInterface | - |
| MyResourceManager | - |
| ProductionDayIterator | M43 L41 |
| BOPDataset | H11 |
| BOPDatasetExporter | C1 H8 H9 H11 H12 M4 M6 M31 M32 L29 |
| BOPDatasetExporterMonoColor | M30 |
| BOPExportSettings / BOPImportSettings | H13 / - |
| BOPSceneIterator | H11 M17 M18 |
| DefectVisibility | L30 |
| FMDatasetExporter / FMDataset / FMExportSettings | C5 H21 M33 L29 / - / H21 |
| LidarScanExporter / LidarExportSettings | H14 M12 L6 / - |
| MaterialPropertiesExporter | H1 H17 H18 M34 L2 |
| MetaDataExporter | L1 |
| ImageSaver | M28 M29 L5 |
| ObjExporter / PLYExporter | L32 / - |
| MitusbaExporter (MitsubaXML not read) | L32 |
| **utils** | |
| ColorEncoding | L27 |
| DisableOnCollision | M22 (triggers it) |
| FalseColor | C1 M27 |
| GeometryUtils | L4 |
| InspectorButton | L10 |
| MaterialTextures | H1 M1 M23 M24 L19 |
| RandomNumberGenerator | M15 |
| SphericalCoordinates | L28 |
| TextureResampler | H6 L1 |
| **CustomPass** | |
| LidarCustomPass / RayPayload / RayTracedDepth | H14 H15 L2 L31 / - / - |
| DrawSegmentationObjectsCustomPass | M3 M4 |
| falseColorShader | C1 M39 |
| CustomShaderRenderToTexturePass | M7 |
| depthShader | H9 |
| NormalShader | - |
| old/CameraDepthBake, old/normal | L32 |
| **Compute / ray tracing shaders** | |
| CCL | M25 L16 |
| DefectCurveGenerator | L18 |
| DefectToLayerMask | L17 |
| DefectVisibilityDiff | - |
| DentedNormalGenerator | H4 L18 |
| DetailmapGenerator | L32 L34 |
| LidarDistancePreview, LidarEnvironmentPreview, LidarEnvironment, LidarRaytracingShader | - |
| LineTextureGenerator | L33 |
| maskToDefectShader | L36 |
| NormalUnpackShader, UnityConvertFunctions | M38 |
| OrangePeelGenerator | - |
| RandomGPU | - |
| ReduceDefectShader | - |
| rustMapGenerator | M35 M36 |
| TextureSynthesizer | L18 |
| VisualMaskShader | C1 M5 |
| **Editor** | |
| ConvertMeshesToPrefabs | M46 |
| GltfToHDRPLitConverter | M48 |
| PipeBoneSceneImporter | - |
| RemoveMissingScripts | - |
| TaggedModelPrefabImporter | M47 |
| GitOperator | M44 M45 |
| GitVersionOnEditor | L37 |
| GitOperatorTest | L38 |
| Other UnityGitVersion scripts | - |
| **Tools** (folder deleted 2026-12-08) | |
