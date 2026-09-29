using UnityEngine;

namespace PawnStorm.Game
{
    /// <summary>
    /// Which build is running: "v1.0 · 2026-09-30 00:24" in a player, "v1.0 · editor" in the Editor.
    /// Unity exposes no build time at runtime, so BuildInfoStamp (Editor) writes it into Resources/<see cref="ResourceName"/>
    /// for the duration of a player build.
    /// </summary>
    public static class BuildInfo
    {
        public const string ResourceName = "build_info";

        static string _text;

        public static string Text => _text ??= $"v{Application.version} · {Stamp()}";

        static string Stamp()
        {
            if (Application.isEditor) return "editor";
            var asset = Resources.Load<TextAsset>(ResourceName);
            return asset != null ? asset.text.Trim() : Application.buildGUID;
        }
    }
}
