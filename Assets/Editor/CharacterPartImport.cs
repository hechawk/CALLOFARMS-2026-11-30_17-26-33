using System.Text.RegularExpressions;
using UnityEditor;

// Import settings for the body parts in Art/Characters, applied when a file is first added. Changes made by hand later are kept.
public class CharacterPartImport : AssetPostprocessor
{
    private const string Folder = "Assets/Art/Characters/";
    private static readonly Regex Channel = new Regex(@"_(D|N|MS|AO|E)\.png$");

    private void OnPreprocessModel()
    {
        if (!assetPath.StartsWith(Folder) || !assetImporter.importSettingsMissing) return;
        var model = (ModelImporter)assetImporter;
        model.globalScale = 0.01f;   // these files are in metres, the player's skeleton is in centimetres
        model.importAnimation = false;
        model.importCameras = false;
        model.importLights = false;
        model.importVisibility = false;
        model.importBlendShapes = false;
        model.materialImportMode = ModelImporterMaterialImportMode.None;   // each part has its own material next to it
        model.importNormals = ModelImporterNormals.Import;
        model.importTangents = ModelImporterTangents.CalculateMikk;
        model.animationType = ModelImporterAnimationType.Generic;
        model.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
    }

    private void OnPreprocessTexture()
    {
        Match match = Channel.Match(assetPath);
        if (!assetPath.StartsWith(Folder) || !match.Success || !assetImporter.importSettingsMissing) return;
        var texture = (TextureImporter)assetImporter;
        string channel = match.Groups[1].Value;
        texture.textureType = channel == "N" ? TextureImporterType.NormalMap : TextureImporterType.Default;
        texture.sRGBTexture = channel == "D" || channel == "E";   // the others are data, not colours
        texture.alphaSource = channel == "MS" ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;

        // Every part in the library is in memory at once, so only the arms, seen up close in first person, get full detail
        bool arm = assetPath.Contains("/ArmL/") || assetPath.Contains("/ArmR/");
        texture.maxTextureSize = arm && (channel == "D" || channel == "N") ? 2048 : 1024;
    }
}
