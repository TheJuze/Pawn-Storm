using System.Collections.Generic;
using System.IO;
using PawnStorm.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace PawnStorm.EditorTools
{
    /// <summary>
    /// Creates (or refreshes) every generated asset and the Main scene. Idempotent: safe to run again.
    /// Menu: Pawn Storm ▸ Setup Project Assets.
    /// </summary>
    public static class PawnStormSetup
    {
        const string Root = "Assets/PawnStorm";
        const string ConfigDir = Root + "/Config";
        const string FontsDir = Root + "/Art/Fonts";
        const string PiecesDir = Root + "/Art/Pieces";
        const string PrefabDir = Root + "/Prefabs/MiniGames";
        const string ScenePath = Root + "/Scenes/Main.unity";

        [MenuItem("Pawn Storm/Setup Project Assets")]
        public static void Run()
        {
            EnsureDir(ConfigDir);
            EnsureDir(PrefabDir);
            EnsureDir(Root + "/Scenes");

            ConfigurePieceTextures();
            FontAsset font = BuildFontChain();
            FontAsset bold = LoadOrCreateFont("NotoSans-Bold", font);

            var rules = LoadOrCreate<RulesConfig>(ConfigDir + "/RulesConfig.asset");
            var registry = LoadOrCreate<MiniGameRegistry>(ConfigDir + "/MiniGameRegistry.asset");
            GameObject[] miniGames =
            {
                CreateMiniGamePrefab<InstantMiniGame>("InstantMiniGame"),
                CreateMiniGamePrefab<HideSeekMiniGame>("HideSeekMiniGame"),
                CreateMiniGamePrefab<WheelMiniGame>("WheelMiniGame"),
                CreateMiniGamePrefab<CardsMiniGame>("CardsMiniGame"),
            };
            foreach (GameObject g in miniGames)
                if (!registry.prefabs.Contains(g)) registry.prefabs.Add(g);
            registry.prefabs.RemoveAll(p => p == null);
            EditorUtility.SetDirty(registry);

            var assets = LoadOrCreate<GameAssets>(ConfigDir + "/GameAssets.asset");
            string[] names = { "P", "N", "B", "R", "Q", "K" };
            for (int i = 0; i < 6; i++)
            {
                assets.whitePieces[i] = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PiecesDir}/w{names[i]}.png");
                assets.blackPieces[i] = AssetDatabase.LoadAssetAtPath<Texture2D>($"{PiecesDir}/b{names[i]}.png");
            }
            assets.font = font;
            assets.boldFont = bold;
            assets.styles = AssetDatabase.LoadAssetAtPath<StyleSheet>(Root + "/UI/PawnStorm.uss");
            assets.welcomeScreen = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "/UI/Welcome.uxml");
            assets.mainMenuScreen = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "/UI/MainMenu.uxml");
            assets.settingsScreen = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Root + "/UI/Settings.uxml");
            assets.rules = rules;
            assets.miniGames = registry;
            EditorUtility.SetDirty(assets);

            PanelSettings panel = CreatePanelSettings(font);
            AssetDatabase.SaveAssets();
            CreateScene(assets, panel);
            Debug.Log("[Pawn Storm] Setup complete.");
        }

        static void EnsureDir(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureDir(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static T LoadOrCreate<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a != null) return a;
            a = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(a, path);
            return a;
        }

        static void ConfigurePieceTextures()
        {
            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { PiecesDir }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                bool changed = imp.textureType != TextureImporterType.Default || !imp.alphaIsTransparency || !imp.mipmapEnabled
                               || imp.npotScale != TextureImporterNPOTScale.None || imp.textureCompression != TextureImporterCompression.Uncompressed;
                if (!changed) continue;
                imp.textureType = TextureImporterType.Default;
                imp.alphaIsTransparency = true;
                imp.mipmapEnabled = true;
                imp.npotScale = TextureImporterNPOTScale.None;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.filterMode = FilterMode.Trilinear;
                imp.SaveAndReimport();
            }
        }

        /// <summary>Noto Sans with fallbacks for chess/duel symbols: Symbols 2 → Symbols → Math.</summary>
        static FontAsset BuildFontChain()
        {
            FontAsset math = LoadOrCreateFont("NotoSansMath-Regular", null);
            FontAsset symbols = LoadOrCreateFont("NotoSansSymbols-Regular", null);
            FontAsset symbols2 = LoadOrCreateFont("NotoSansSymbols2-Regular", null);
            FontAsset main = LoadOrCreateFont("NotoSans-Regular", null);
            main.fallbackFontAssetTable = new List<FontAsset> { symbols2, symbols, math };

            // Pre-fill the dynamic atlases with everything the UI uses, so playing the game
            // does not keep rewriting the font assets (and the git diff) glyph by glyph.
            main.TryAddCharacters(TextCharacters, out _);
            foreach (FontAsset fallback in main.fallbackFontAssetTable) fallback.TryAddCharacters(SymbolCharacters, out _);
            foreach (FontAsset fa in new[] { main, symbols2, symbols, math }) EditorUtility.SetDirty(fa);
            return main;
        }

        static readonly string TextCharacters = BuildTextCharacters();
        const string SymbolCharacters = "✓✗⇄↩†⚕⚔⚡⛔⚠▼⏮◀▶⏭↶✖½⚑≡∞…×−→←·—–«»№≤🗡🛡";

        static string BuildTextCharacters()
        {
            var sb = new System.Text.StringBuilder();
            for (char c = ' '; c <= '~'; c++) sb.Append(c);
            for (char c = 'А'; c <= 'я'; c++) sb.Append(c);
            sb.Append("Ёё…—–«»№·×−→←½∞");
            return sb.ToString();
        }

        static FontAsset LoadOrCreateFont(string fileName, FontAsset fallbackFrom)
        {
            string assetPath = $"{FontsDir}/{fileName} SDF.asset";
            var existing = AssetDatabase.LoadAssetAtPath<FontAsset>(assetPath);
            if (existing != null) return existing;

            var font = AssetDatabase.LoadAssetAtPath<Font>($"{FontsDir}/{fileName}.ttf");
            FontAsset fa = FontAsset.CreateFontAsset(font, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic, true);
            fa.name = fileName + " SDF";
            AssetDatabase.CreateAsset(fa, assetPath);
            fa.atlasTextures[0].name = fileName + " Atlas";
            AssetDatabase.AddObjectToAsset(fa.atlasTextures[0], fa);
            fa.material.name = fileName + " Material";
            AssetDatabase.AddObjectToAsset(fa.material, fa);
            if (fallbackFrom != null) fa.fallbackFontAssetTable = new List<FontAsset>(fallbackFrom.fallbackFontAssetTable);
            EditorUtility.SetDirty(fa);
            return fa;
        }

        static GameObject CreateMiniGamePrefab<T>(string name) where T : Component
        {
            string path = $"{PrefabDir}/{name}.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null && existing.GetComponent<T>() != null) return existing;
            var go = new GameObject(name);
            go.AddComponent<T>();
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        static PanelSettings CreatePanelSettings(FontAsset font)
        {
            var ps = LoadOrCreate<PanelSettings>(ConfigDir + "/PawnStormPanelSettings.asset");
            ps.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "/UI/PawnStormTheme.tss");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            ps.clearColor = true;
            ps.colorClearValue = new Color32(0x16, 0x15, 0x12, 0xff);
            EditorUtility.SetDirty(ps);
            return ps;
        }

        static void CreateScene(GameAssets assets, PanelSettings panel)
        {
            // Never throw away unsaved edits in any open scene (Main included).
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Debug.LogWarning("[Pawn Storm] Scene setup skipped: unsaved scene changes were kept.");
                return;
            }

            Scene loadedMain = SceneManager.GetSceneByPath(ScenePath);
            Scene scene;
            if (loadedMain.IsValid() && loadedMain.isLoaded)
            {
                scene = loadedMain;
                SceneManager.SetActiveScene(scene);
            }
            else
            {
                scene = File.Exists(ScenePath)
                    ? EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single)
                    : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }

            Camera cam = Object.FindAnyObjectByType<Camera>();
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = camGo.AddComponent<Camera>();
                cam.orthographic = true;
                camGo.transform.position = new Vector3(0, 0, -10);
            }
            if (Object.FindAnyObjectByType<AudioListener>() == null) cam.gameObject.AddComponent<AudioListener>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(0x16, 0x15, 0x12, 0xff);

            AppRoot app = Object.FindAnyObjectByType<AppRoot>();
            GameObject appGo = app != null ? app.gameObject : new GameObject("App");
            // Explicit checks: `??` would not see Unity's "fake null" for missing components.
            // UIDocument is superseded by PanelRenderer (Unity 6.6); an old scene is migrated here.
            var oldDoc = appGo.GetComponent<UIDocument>();
            if (oldDoc != null) Object.DestroyImmediate(oldDoc);
            var renderer = appGo.GetComponent<PanelRenderer>();
            if (renderer == null) renderer = appGo.AddComponent<PanelRenderer>();
            // Via SerializedObject: the panelSettings property setter does not persist in edit mode.
            var rendererSo = new SerializedObject(renderer);
            rendererSo.FindProperty("m_PanelSettings").objectReferenceValue = panel;
            rendererSo.ApplyModifiedPropertiesWithoutUndo();
            if (appGo.GetComponent<AudioSource>() == null) appGo.AddComponent<AudioSource>();
            if (appGo.GetComponent<Sfx>() == null) appGo.AddComponent<Sfx>();
            if (app == null) app = appGo.AddComponent<AppRoot>();
            var so = new SerializedObject(app);
            so.FindProperty("assets").objectReferenceValue = assets;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Without this SaveScene may skip writing the reference changes made above.
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);

            var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
                if (s.path != ScenePath) scenes.Add(new EditorBuildSettingsScene(s.path, false));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
