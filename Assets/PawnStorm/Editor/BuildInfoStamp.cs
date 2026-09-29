using System;
using System.IO;
using PawnStorm.Game;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace PawnStorm.EditorTools
{
    /// <summary>
    /// Writes the build time into Resources/build_info.txt for <see cref="BuildInfo"/> and removes it after the build.
    /// A failed build can leave the file behind; it is git-ignored and overwritten by the next build.
    /// </summary>
    public sealed class BuildInfoStamp : IPreprocessBuildWithReport, IPostprocessBuildWithReport
    {
        const string Dir = "Assets/PawnStorm/Resources";
        static string FilePath => $"{Dir}/{BuildInfo.ResourceName}.txt";

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            AssetDatabase.ImportAsset(FilePath, ImportAssetOptions.ForceSynchronousImport);
        }

        public void OnPostprocessBuild(BuildReport report)
        {
            AssetDatabase.DeleteAsset(FilePath);
            if (Directory.Exists(Dir) && Directory.GetFileSystemEntries(Dir).Length == 0)
                AssetDatabase.DeleteAsset(Dir);
        }
    }
}
