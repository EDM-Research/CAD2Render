using System.Collections.Generic;
using UnityEngine.Rendering;
using System;
using UnityEngine.Rendering.RendererUtils;

namespace UnityEngine.Rendering.HighDefinition
{
    /// <summary>
    /// Create segmentation masks for objects with the false color component
    /// 
    /// </summary>
    [System.Serializable]
    class CustomShaderRenderToTexturePass : CustomPass
    {
        // Override material
        public Material overrideMaterial = null;

        public RenderTexture targetTexture = null;
        // Only the layers this camera renders (e.g. not the missing parts). Not set: all layers.
        public Camera layerCamera = null;

        static ShaderTagId[] shaderTags;
        public Color backgroundColor;

        public CustomShaderRenderToTexturePass(Material overrideMaterial, Color backgroundColor, RenderTexture targetTexture) : base()
        {
            this.overrideMaterial = overrideMaterial;
            this.backgroundColor = backgroundColor;
            this.targetTexture = targetTexture;
        }

        protected override void Setup(ScriptableRenderContext renderContext, CommandBuffer cmd)
        {
            shaderTags = new ShaderTagId[]
            {
                new ShaderTagId("DepthOnly"),
                new ShaderTagId("DepthForwardOnly"),
            };
        }

        protected ShaderTagId[] GetShaderTagIds()
        {
            return shaderTags;
        }

        /***
         * Render the segmentation mask
         * when targetTextureArray is set it wil render the objects in each slice seperatly without obstructions
         * only one render can be done each frame, so a min of targetTextureArray.volumeDepth +1 frames need to be renderd before all segmentation masks are completed!
         */
        protected override void Execute(CustomPassContext ctx)
        {
            const int forwardOnlyPassIndex = 0;
            var result = new RendererListDesc(shaderTags, ctx.cullingResults, ctx.hdCamera.camera)
            {
                rendererConfiguration = PerObjectData.None,
                renderQueueRange = RenderQueueRange.all,

                overrideMaterial = overrideMaterial,
                overrideMaterialPassIndex = forwardOnlyPassIndex,
                sortingCriteria = SortingCriteria.BackToFront,
                excludeObjectMotionVectors = false,
                layerMask = layerCamera != null ? layerCamera.cullingMask : ~0,
            };

            
            CoreUtils.SetRenderTarget(ctx.cmd, targetTexture, ClearFlag.All, backgroundColor);
            CoreUtils.DrawRendererList(ctx.renderContext, ctx.cmd, ctx.renderContext.CreateRendererList(result));
        }

        /// <inheritdoc />
        public override IEnumerable<Material> RegisterMaterialForInspector() { yield return overrideMaterial; }
    }
}
