using System;
using UnityEditor;
using UnityEngine;

namespace Railbound.Editor
{
    /// <summary>
    /// Sets the game version (PlayerSettings.bundleVersion, read in game as Application.version) from the command line, so a
    /// release commit can carry it without hand-editing ProjectSettings.asset. The OneEngine Store uses this version as the
    /// build id of a launch ticket.
    ///   Unity -batchmode -quit -projectPath . -executeMethod Railbound.Editor.ReleaseVersion.SetFromArgs -releaseVersion 1.1
    /// </summary>
    public static class ReleaseVersion
    {
        public static void SetFromArgs()
        {
            string version = null;
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == "-releaseVersion") version = args[i + 1];
            if (string.IsNullOrWhiteSpace(version) || !System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+(\.\d+){1,3}$"))
            {
                Debug.LogError("[ReleaseVersion] -releaseVersion <major.minor[.patch]> is required, got '" + version + "'");
                EditorApplication.Exit(2);
                return;
            }
            string before = PlayerSettings.bundleVersion;
            PlayerSettings.bundleVersion = version;
            AssetDatabase.SaveAssets();
            Debug.Log("[ReleaseVersion] bundleVersion " + before + " -> " + PlayerSettings.bundleVersion);
            EditorApplication.Exit(0);
        }
    }
}
