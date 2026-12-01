using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using static Assets.Scripts.io.ExportDatasetInterface;

namespace Assets.Scripts.io.BOP
{
    [CreateAssetMenu(fileName = "Untitled Dataset", menuName = "Cad2Render/Export settings/New BOP export settings", order = 3)]
    public class BOPExportSettings : ScriptableObject
    {
        [Tooltip("Extension of generated images and masks.")]
        public ImageSaver.Extension outputExt = ImageSaver.Extension.png;

        public bool exportRender = true;//
        [Tooltip("Only when Split Defect Rendering is on in the main export settings: also save the render without defects (rgb_without_defects/).")]
        public bool exportRenderWithoutDefects = true;
        public bool exportSegmentationMasks = true;//
        [Tooltip("If more objects need to be exported, a single colored segmentation mask is exported instead of seperate masks for each object.")]
        public int maxSegmentationObjects = 20;
        public bool exportCameraData = true;//
        public bool exportObjectData = true;//
        [Tooltip("Write each object model once as bop/models/obj_XXXXXX.ply (mm, BOP model frame). Requires Export Object Data.")]
        public bool exportModels = false;
        public bool exportKeypoints = false;//
        [Tooltip("A keypoint is visible when it is at most this far (mm) behind the visible surface. Too small: keypoints on sloped surfaces count as hidden.")]
        public float keypointDepthMargin = 1.0f;
        public bool exportDepth = true;//

        [Tooltip("Format of depth map export")]
        public ImageSaver.Extension depthMapExt = ImageSaver.Extension.png;
        [Tooltip("The max distance the depth in mm texture displays correctly, further away objects wil be sturated. Lower values mean more detailed depth texture")]
        public float maxDepthDistance = 1000.0f;

        // Defect visibility: with Split Defect Rendering the render with and without defects are compared, the second most
        // significant bit (64) of the defect mask values is only set for defects that are visible in the render.
        [Header("Defect visibility (only with Split Defect Rendering in the main export settings)")]
        [Tooltip("Shift tolerance in px: differences explainable by a shift of up to this many pixels (aliasing, edge jitter) are ignored.")]
        public int visibilityShiftTolerance = 1;
        [Tooltip("Difference (0-255) above which a pixel counts as changed by a defect.")]
        public float visibilityPixelThreshold = 4.0f;
        [Tooltip("A defect is visible when the score of its best blob of changed pixels reaches this. Score = sum over the blob of min(difference - pixel threshold, score cap).")]
        public float visibilityScoreThreshold = 10.0f;
        [Tooltip("Maximum a single pixel adds to the score, so one hot pixel cannot make a defect visible on its own.")]
        public float visibilityScoreCap = 8.0f;
        [Tooltip("Radius (px) the defect mask is grown before grouping: defect blobs that touch after this are judged as one defect.")]
        public int visibilityGroupDilate = 4;
        [Tooltip("Radius (px) the changed pixels are eroded for the 'something left' test: removes thin 1-2 px streaks, but also small real defects. 0 = off.")]
        public int visibilityDiffErode = 0;
        [Tooltip("Write the score of every defect group to scene_defect_visibility.json (for tuning the thresholds).")]
        public bool exportDefectVisibilityScores = true;
    }
}
