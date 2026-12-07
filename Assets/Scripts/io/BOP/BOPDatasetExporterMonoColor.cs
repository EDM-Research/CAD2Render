using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Assets.Scripts.io.BOP
{
    class BOPDatasetExporterMonoColor : BOPDatasetExporter
    {
        protected override void setupExportPath()
        {
            base.setupExportPath();
            ensureDir(getFullPath() + "monoColor/");
        }

        protected override IEnumerable<string> imageFolders()
        {
            return base.imageFolders().Concat(new[] { "monoColor/", "monoColor_without_defects/" });
        }

        public override IEnumerator exportFrame(List<GameObject> instantiated_models, Camera camera, int fileID)
        {
            yield return base.exportFrame(instantiated_models, camera, fileID);
            fileID += 1;
            if (dataset.exportRender)
                imageSaver.SaveLuminance(renderTexture, getFullPath() + "monoColor/" + fileID.ToString("D6"), dataset.outputExt, true);
        }

        public override IEnumerator exportFrameWithoutDefects(Camera camera, int fileID)
        {
            yield return base.exportFrameWithoutDefects(camera, fileID);
            fileID += 1;
            if (dataset.exportRender && dataset.exportRenderWithoutDefects)
            {
                ensureDir(getFullPath() + "monoColor_without_defects/");
                imageSaver.SaveLuminance(renderTexture, getFullPath() + "monoColor_without_defects/" + fileID.ToString("D6"), dataset.outputExt, true);
            }
        }
    }
}
