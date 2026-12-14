using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// UIを和風（朱・金・黒漆＋しっぽり明朝）にそろえる。メニュー「KoiKoi > 和風テーマを適用」から実行する。
/// 3つのシーンと役一覧プレハブを開いて書き換え、保存する（何度実行しても同じ結果になる）。
/// 画像は Tools/generate_ui.py で作り直せる。
/// </summary>
public static partial class WafuThemeApplier
{
    private static class WafuPalette
    {
        public static readonly Color Sumi = Hex(0x2B2118);  // 墨
        public static readonly Color Washi = Hex(0xF4EBD6); // 和紙
        public static readonly Color Kin = Hex(0xD9B45A);   // 金
        public static readonly Color Kuro = Hex(0x16110E);  // 黒漆

        private static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
    }

    private const string FontRegularPath = "Assets/Fonts/ShipporiMincho-Regular.ttf";
    private const string FontBoldPath = "Assets/Fonts/ShipporiMincho-Bold.ttf";
    private const string SpriteDir = "Assets/Graphics/Sprites/UI/Wafu/";

    private static readonly string[] ScenePaths =
    {
        "Assets/Scenes/Title.unity",
        "Assets/Scenes/InGameScene.unity",
        "Assets/Scenes/Result.unity",
    };

    private const string YakuListPrefabPath = "Assets/Prefabs/YakuListPanel.prefab";

    // 9スライスの枠幅（左, 下, 右, 上）。Tools/generate_ui.py の絵と合わせてある
    private static readonly Dictionary<string, Vector4> SpriteBorders = new Dictionary<string, Vector4>
    {
        { "ButtonShu", new Vector4(24, 24, 24, 24) },
        { "PanelKuro", new Vector4(44, 44, 44, 44) },
        { "PanelWashi", new Vector4(12, 12, 12, 12) },
        { "BandKuro", new Vector4(0, 10, 0, 10) },
        { "ScrollTrack", new Vector4(10, 12, 10, 12) },
        { "ScrollHandle", new Vector4(10, 12, 10, 12) },
        { "RowKuro", new Vector4(4, 4, 4, 4) },
    };

    // Unity 内蔵のUI素材が入っている場所（ここのスプライト・フォントが残っていたら「デフォルトっぽい」見た目）
    private const string BuiltinExtraPath = "Resources/unity_builtin_extra";
    private const string BuiltinPath = "Library/unity default resources";

    // 名前で役割が決まっている画像
    private static readonly HashSet<string> BandImages = new HashSet<string> { "Band", "CutInYakuBackplate" };
    private static readonly HashSet<string> DimmerImages = new HashSet<string> { "BlackBackground", "Dimmer" };
    private static readonly HashSet<string> KuroPanelImages = new HashSet<string> { "YakuFrame", "Window" };
    private static readonly HashSet<string> WashiPanelImages = new HashSet<string> { "PlayerScorePanel", "EnemyScorePanel" };

    private class Assets
    {
        public Font Regular;
        public Font Bold;
        public Sprite Button;
        public Sprite PanelKuro;
        public Sprite PanelWashi;
        public Sprite Band;
        public Sprite ScrollTrack;
        public Sprite ScrollHandle;
        public Sprite Row;
    }

    private static readonly List<string> Leftovers = new List<string>();

    private static int _changed;

    [MenuItem("KoiKoi/和風テーマを適用")]
    public static void Apply()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning("和風テーマ: プレイ中は適用できません。プレイを止めてから実行してください。");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Assets assets = LoadAssets();
        if (assets == null) return;

        string originalScene = SceneManager.GetActiveScene().path;
        _changed = 0;
        Leftovers.Clear();
        ClearLegibilityCache();
        // 役一覧プレハブは対局シーンに出るので、対局シーンの背景を使う
        Backdrop prefabBackdrop = new Backdrop { Color = WafuPalette.Kuro, Busy = true };

        try
        {
            foreach (string path in ScenePaths)
            {
                Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                int before = _changed;
                foreach (GameObject root in scene.GetRootGameObjects()) ApplyTo(root, assets);
                ApplyTitleControllerColors(scene);

                Backdrop backdrop = SceneBackdrop(scene);
                if (path == "Assets/Scenes/InGameScene.unity") prefabBackdrop = backdrop;
                foreach (GameObject root in scene.GetRootGameObjects()) FixTexts(root, backdrop, scene.name);
                foreach (GameObject root in scene.GetRootGameObjects()) CollectLeftovers(root, scene.name);

                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
                Debug.Log($"和風テーマ: {path} を {_changed - before} か所変更しました。");
            }

            GameObject prefabRoot = PrefabUtility.LoadPrefabContents(YakuListPrefabPath);
            try
            {
                int before = _changed;
                ApplyTo(prefabRoot, assets);
                FixTexts(prefabRoot, prefabBackdrop, "YakuListPanel.prefab");
                CollectLeftovers(prefabRoot, "YakuListPanel.prefab");
                PrefabUtility.SaveAsPrefabAsset(prefabRoot, YakuListPrefabPath);
                Debug.Log($"和風テーマ: {YakuListPrefabPath} を {_changed - before} か所変更しました。");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(prefabRoot);
            }
        }
        finally
        {
            if (!string.IsNullOrEmpty(originalScene)) EditorSceneManager.OpenScene(originalScene, OpenSceneMode.Single);
        }

        Debug.Log($"和風テーマの適用が終わりました（合計 {_changed} か所）。");
        if (Leftovers.Count == 0)
        {
            Debug.Log("和風テーマ: 残っている内蔵スプライト・内蔵フォントは 0 件です。");
        }
        else
        {
            Debug.LogWarning($"和風テーマ: 内蔵スプライト・内蔵フォントがまだ {Leftovers.Count} 件残っています。\n" + string.Join("\n", Leftovers));
        }
    }

    // ---------------------------------------------------------------- 読み込み

    private static Assets LoadAssets()
    {
        foreach (KeyValuePair<string, Vector4> pair in SpriteBorders)
        {
            ConfigureSpriteImport(SpriteDir + pair.Key + ".png", pair.Value);
        }

        var assets = new Assets
        {
            Regular = AssetDatabase.LoadAssetAtPath<Font>(FontRegularPath),
            Bold = AssetDatabase.LoadAssetAtPath<Font>(FontBoldPath),
            Button = LoadSprite("ButtonShu"),
            PanelKuro = LoadSprite("PanelKuro"),
            PanelWashi = LoadSprite("PanelWashi"),
            Band = LoadSprite("BandKuro"),
            ScrollTrack = LoadSprite("ScrollTrack"),
            ScrollHandle = LoadSprite("ScrollHandle"),
            Row = LoadSprite("RowKuro"),
        };

        if (assets.Regular == null || assets.Bold == null || assets.Button == null ||
            assets.PanelKuro == null || assets.PanelWashi == null || assets.Band == null ||
            assets.ScrollTrack == null || assets.ScrollHandle == null || assets.Row == null)
        {
            Debug.LogError("和風テーマ: フォントか画像が見つかりません。Assets/Fonts と " + SpriteDir + " を確認してください。");
            return null;
        }
        return assets;
    }

    private static Sprite LoadSprite(string name) => AssetDatabase.LoadAssetAtPath<Sprite>(SpriteDir + name + ".png");

    private static void ConfigureSpriteImport(string path, Vector4 border)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null)
        {
            Debug.LogWarning($"和風テーマ: {path} がありません。Tools/generate_ui.py を実行してください。");
            return;
        }

        bool dirty = importer.textureType != TextureImporterType.Sprite
                     || importer.spriteImportMode != SpriteImportMode.Single
                     || importer.spriteBorder != border
                     || importer.mipmapEnabled
                     || importer.textureCompression != TextureImporterCompression.Uncompressed;
        if (!dirty) return;

        importer.textureType = TextureImporterType.Sprite;
        importer.spriteImportMode = SpriteImportMode.Single;
        importer.spriteBorder = border;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = false;
        importer.filterMode = FilterMode.Bilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    // ---------------------------------------------------------------- 適用

    private static void ApplyTo(GameObject root, Assets assets)
    {
        foreach (Button button in root.GetComponentsInChildren<Button>(true)) StyleButton(button, assets);
        foreach (Image image in root.GetComponentsInChildren<Image>(true)) StyleImage(image, assets);
        foreach (Text text in root.GetComponentsInChildren<Text>(true)) StyleText(text, assets);
    }

    private static void StyleButton(Button button, Assets assets)
    {
        if (button.targetGraphic is Image image)
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.Button);
            image.color = Color.white;
        }

        Undo.RecordObject(button, "Wafu Theme");
        ColorBlock colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1f, 0.93f, 0.82f, 1f);
        colors.pressedColor = new Color(0.72f, 0.66f, 0.6f, 1f);
        colors.selectedColor = Color.white;
        colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.6f);
        button.colors = colors;
        _changed++;
    }

    private static void StyleImage(Image image, Assets assets)
    {
        if (image.GetComponent<Button>() != null) return; // ボタンは StyleButton で済んでいる

        string name = image.gameObject.name;
        float alpha = image.color.a;

        if (BandImages.Contains(name))
        {
            Undo.RecordObject(image, "Wafu Theme");
            image.sprite = assets.Band;
            image.type = Image.Type.Tiled;
            image.color = new Color(1f, 1f, 1f, alpha);
            _changed++;
        }
        else if (DimmerImages.Contains(name))
        {
            Undo.RecordObject(image, "Wafu Theme");
            Color c = WafuPalette.Kuro;
            c.a = alpha;
            image.color = c;
            _changed++;
        }
        else if (KuroPanelImages.Contains(name))
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.PanelKuro);
            image.color = new Color(1f, 1f, 1f, Mathf.Max(alpha, 0.95f));
            _changed++;
        }
        else if (WashiPanelImages.Contains(name))
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.PanelWashi);
            image.color = Color.white;
            _changed++;
        }
        else if (image.GetComponent<Scrollbar>() != null)
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.ScrollTrack);
            image.color = Color.white;
            _changed++;
        }
        else if (name == "Handle")
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.ScrollHandle);
            image.color = Color.white;
            _changed++;
        }
        else if (name == "RowTemplate")
        {
            Undo.RecordObject(image, "Wafu Theme");
            SetSliced(image, assets.Row);
            image.color = Color.white;
            _changed++;
        }
        else if (IsBuiltin(image.sprite))
        {
            // ルールに名前のない、Unity 内蔵スプライトの画像は黒漆の板にする（透明度は保つ）
            Undo.RecordObject(image, "Wafu Theme");
            Debug.Log($"和風テーマ: 内蔵スプライトの画像 {GetPath(image.transform)} を黒漆の板にしました。", image);
            SetSliced(image, assets.PanelKuro);
            image.color = new Color(1f, 1f, 1f, alpha);
            _changed++;
        }
    }

    private static bool IsBuiltin(Object asset)
    {
        if (asset == null) return false;
        string path = AssetDatabase.GetAssetPath(asset);
        return path == BuiltinExtraPath || path == BuiltinPath;
    }

    private static string GetPath(Transform t)
    {
        string path = t.name;
        while (t.parent != null)
        {
            t = t.parent;
            path = t.name + "/" + path;
        }
        return path;
    }

    /// <summary>適用し終わった後に、まだ残っている内蔵スプライト・内蔵フォントを数える</summary>
    private static void CollectLeftovers(GameObject root, string where)
    {
        foreach (Image image in root.GetComponentsInChildren<Image>(true))
        {
            if (IsBuiltin(image.sprite)) Leftovers.Add($"{where}: {GetPath(image.transform)}（内蔵スプライト {image.sprite.name}）");
        }
        foreach (Text text in root.GetComponentsInChildren<Text>(true))
        {
            if (text.font == null || IsBuiltin(text.font)) Leftovers.Add($"{where}: {GetPath(text.transform)}（内蔵フォント）");
        }
    }

    private static void SetSliced(Image image, Sprite sprite)
    {
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.fillCenter = true;

        // 小さい枠では縁が太くなりすぎないよう、高さに合わせて縁を細くする
        Vector4 border = sprite.border;
        float height = ((RectTransform)image.transform).rect.height;
        float needed = border.y + border.w;
        image.pixelsPerUnitMultiplier = height > 0f ? Mathf.Max(1f, needed / (height * 0.6f)) : 1f;
    }

    private static void StyleText(Text text, Assets assets)
    {
        Undo.RecordObject(text, "Wafu Theme");

        string name = text.gameObject.name;
        bool inButton = text.GetComponentInParent<Button>(true) != null;
        Color original = text.color;

        text.font = inButton || text.fontSize >= 40 || name == "Title" ? assets.Bold : assets.Regular;

        if (inButton)
        {
            text.color = WafuPalette.Washi;
            SetEffect<Shadow>(text, new Vector2(1.5f, -1.5f));
        }
        else if (name == "YakuText")
        {
            text.color = WafuPalette.Washi;
        }
        else if (name == "PointText" || name == "Points" || name == "Title")
        {
            text.color = WafuPalette.Kin;
        }
        else if (name == "StatusBadge")
        {
            text.color = WafuPalette.Kin;
            SetEffect<Outline>(text, new Vector2(2f, -2f));
        }
        else if (IsLight(original))
        {
            // 白っぽい文字（告知・カットインの役名・結果・役一覧の行など）は和紙色に縁取りをつける
            text.color = KeepAlpha(WafuPalette.Washi, original);
            SetEffect<Outline>(text, new Vector2(2f, -2f));
        }
        else if (IsGold(original))
        {
            text.color = KeepAlpha(WafuPalette.Kin, original);
        }
        else
        {
            // 明るい台紙・和紙の上の暗い文字は墨色に
            text.color = KeepAlpha(WafuPalette.Sumi, original);
        }
        _changed++;
    }

    private static void SetEffect<T>(Text text, Vector2 distance) where T : Shadow
    {
        Shadow effect = text.GetComponent<Shadow>();
        if (effect == null || effect.GetType() != typeof(T))
        {
            if (effect != null) Undo.DestroyObjectImmediate(effect);
            effect = Undo.AddComponent<T>(text.gameObject);
        }
        Undo.RecordObject(effect, "Wafu Theme");
        Color c = WafuPalette.Sumi;
        c.a = 0.9f;
        effect.effectColor = c;
        effect.effectDistance = distance;
    }

    private static bool IsLight(Color c) => c.r > 0.8f && c.g > 0.8f && c.b > 0.8f;

    private static bool IsGold(Color c) => c.r > 0.8f && c.g > 0.6f && c.b < 0.6f;

    private static Color KeepAlpha(Color color, Color original)
    {
        color.a = original.a;
        return color;
    }

    /// <summary>難易度ボタンの「選択中／未選択」の色を、朱のボタンに合う濃淡にする</summary>
    private static void ApplyTitleControllerColors(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (TitleController controller in root.GetComponentsInChildren<TitleController>(true))
            {
                var so = new SerializedObject(controller);
                so.FindProperty("selectedColor").colorValue = TitleController.DefaultSelectedColor;
                so.FindProperty("unselectedColor").colorValue = TitleController.DefaultUnselectedColor;
                so.ApplyModifiedProperties();
                _changed++;
            }
        }
    }
}
