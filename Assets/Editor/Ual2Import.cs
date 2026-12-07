using UnityEditor;

namespace Sabizan.Editor
{
    sealed class Ual2Import : AssetPostprocessor
    {
        void OnPreprocessModel()
        {
            if (assetPath != "Assets/Resources/UAL2/UAL2_Standard.fbx") return;

            var importer = (ModelImporter)assetImporter;
            importer.bakeAxisConversion = true;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.motionNodeName = "Armature/root";
        }
    }
}
