using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 和風テーマの仕上げ：文字のはみ出しと、背景に溶けて読みにくい文字をなくす。
/// 文字ごとに「実際に後ろに見えるもの」（手前の画像を重ねた色、なければシーンの背景）を調べ、
/// 背景との明暗の差（コントラスト比）が足りなければ文字色を変え、縁取りをつける。
/// </summary>
public static partial class WafuThemeApplier
{
    private struct Backdrop
    {
        public Color Color;
        public bool Busy; // 模様や絵があってムラのある背景（縁取りが必要）
    }

    private struct SpriteStat
    {
        public Color Average;   // 不透明な部分の平均色
        public float Coverage;  // 不透明な部分の割合（0〜1）
        public bool Busy;
    }

    // これより暗い背景には明るい文字、明るい背景には暗い文字（和紙色と墨色のコントラストが等しくなる明るさ）
    private const float DarkBackgroundLuminance = 0.19f;
    private const float MinContrast = 4.5f;      // これより低いと文字色を変える
    private const float OutlineContrast = 7f;    // これより低いか背景にムラがあれば縁取りをつける
    private const float BusyLuminanceDeviation = 0.12f;

    private static readonly Dictionary<Object, SpriteStat> StatCache = new Dictionary<Object, SpriteStat>();

    private static void ClearLegibilityCache() => StatCache.Clear();

    private static void FixTexts(GameObject root, Backdrop backdrop, string where)
    {
        Graphic[] graphics = root.GetComponentsInChildren<Graphic>(true); // 階層順＝描画順
        foreach (Text text in root.GetComponentsInChildren<Text>(true))
        {
            Undo.RecordObject(text, "Wafu Theme");
            PreventOverflow(text);
            EnsureLegible(text, BackgroundOf(text, graphics, backdrop), where);
            _changed++;
        }
    }

    // ---------------------------------------------------------------- はみ出し

    private static void PreventOverflow(Text text)
    {
        // 大きさを文字に合わせて変える文字は、はみ出さないので触らない
        if (text.GetComponent<ContentSizeFitter>() != null) return;
        HorizontalOrVerticalLayoutGroup layout = text.transform.parent != null
            ? text.transform.parent.GetComponent<HorizontalOrVerticalLayoutGroup>()
            : null;
        if (layout != null && (layout.childControlWidth || layout.childControlHeight)) return;

        // 枠に入りきらないときは、設計の大きさから半分弱まで自動で縮める
        int design = text.resizeTextForBestFit ? Mathf.Max(text.resizeTextMaxSize, text.fontSize) : text.fontSize;
        text.fontSize = design;
        text.resizeTextForBestFit = true;
        text.resizeTextMaxSize = design;
        text.resizeTextMinSize = Mathf.Clamp(Mathf.RoundToInt(design * 0.45f), 10, design);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Truncate;
    }

    // ---------------------------------------------------------------- 背景を調べる

    /// <summary>シーンの一番奥に見えるもの：一番大きいスプライト（畳など）か、カメラの背景色</summary>
    private static Backdrop SceneBackdrop(Scene scene)
    {
        SpriteRenderer biggest = null;
        float biggestArea = 0f;
        Camera camera = null;
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (SpriteRenderer sr in root.GetComponentsInChildren<SpriteRenderer>(false))
            {
                if (sr.sprite == null || !sr.enabled) continue;
                float area = sr.bounds.size.x * sr.bounds.size.y;
                if (area > biggestArea)
                {
                    biggestArea = area;
                    biggest = sr;
                }
            }
            if (camera == null) camera = root.GetComponentInChildren<Camera>(false);
        }

        if (biggest != null)
        {
            SpriteStat stat = StatOf(biggest.sprite);
            return new Backdrop { Color = Multiply(stat.Average, biggest.color), Busy = stat.Busy };
        }
        if (camera != null && camera.clearFlags == CameraClearFlags.SolidColor)
        {
            return new Backdrop { Color = camera.backgroundColor, Busy = false };
        }
        // 空（スカイボックス）は色にムラがあるので、中くらいの青灰色として縁取りをつける
        return new Backdrop { Color = new Color(0.4f, 0.47f, 0.55f), Busy = true };
    }

    /// <summary>文字の中心の後ろに描かれている画像を、奥から順に重ねた色</summary>
    private static Backdrop BackgroundOf(Text text, Graphic[] graphics, Backdrop backdrop)
    {
        Color color = backdrop.Color;
        bool busy = backdrop.Busy;
        Vector3 center = WorldCenter(text.rectTransform);

        foreach (Graphic graphic in graphics)
        {
            if (graphic == text) break;
            if (graphic is Text || !graphic.enabled) continue;
            if (!VisibleTogether(graphic.transform, text.transform)) continue;
            Mask mask = graphic.GetComponent<Mask>();
            if (mask != null && mask.enabled && !mask.showMaskGraphic) continue;
            if (!Contains(graphic.rectTransform, center)) continue;

            SpriteStat stat = StatOf(graphic);
            float alpha = graphic.color.a * stat.Coverage;
            if (alpha < 0.05f) continue;

            color = Color.Lerp(color, Multiply(stat.Average, graphic.color), alpha);
            busy = alpha > 0.85f ? stat.Busy : busy || stat.Busy;
        }
        color.a = 1f;
        return new Backdrop { Color = color, Busy = busy };
    }

    /// <summary>画像が文字と一緒に表示されるか（非表示の親が、文字の親でもあれば一緒に出る）</summary>
    private static bool VisibleTogether(Transform graphic, Transform text)
    {
        for (Transform t = graphic; t != null; t = t.parent)
        {
            if (!t.gameObject.activeSelf && !text.IsChildOf(t)) return false;
        }
        return true;
    }

    private static Vector3 WorldCenter(RectTransform rect)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        return (corners[0] + corners[2]) * 0.5f;
    }

    private static bool Contains(RectTransform rect, Vector3 point)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        float minX = Mathf.Min(corners[0].x, corners[2].x), maxX = Mathf.Max(corners[0].x, corners[2].x);
        float minY = Mathf.Min(corners[0].y, corners[2].y), maxY = Mathf.Max(corners[0].y, corners[2].y);
        return point.x >= minX && point.x <= maxX && point.y >= minY && point.y <= maxY;
    }

    private static SpriteStat StatOf(Graphic graphic)
    {
        if (graphic is Image image && image.sprite != null) return StatOf(image.sprite);
        if (graphic is RawImage raw && raw.texture is Texture2D tex) return StatOfTexture(tex, new Rect(0, 0, 1, 1), Vector4.zero);
        return new SpriteStat { Average = Color.white, Coverage = 1f, Busy = false };
    }

    private static SpriteStat StatOf(Sprite sprite)
    {
        Texture2D tex = sprite.texture;
        if (tex == null) return new SpriteStat { Average = Color.white, Coverage = 1f, Busy = false };
        var uv = new Rect(sprite.rect.x / tex.width, sprite.rect.y / tex.height,
                          sprite.rect.width / tex.width, sprite.rect.height / tex.height);
        // 9スライスの画像は、文字が乗る真ん中の部分だけを見る
        Vector4 border = sprite.border;
        var inner = new Vector4(border.x / sprite.rect.width, border.y / sprite.rect.height,
                                border.z / sprite.rect.width, border.w / sprite.rect.height);
        if (inner.x + inner.z >= 0.95f || inner.y + inner.w >= 0.95f) inner = Vector4.zero;
        return StatOfTexture(sprite, tex, uv, inner);
    }

    private static SpriteStat StatOfTexture(Texture2D tex, Rect uv, Vector4 inner) => StatOfTexture(tex, tex, uv, inner);

    private static SpriteStat StatOfTexture(Object key, Texture2D tex, Rect uv, Vector4 inner)
    {
        if (StatCache.TryGetValue(key, out SpriteStat cached)) return cached;

        // 内蔵の画像（白い UISprite など）や読めない画像は白とみなす
        var stat = new SpriteStat { Average = Color.white, Coverage = 1f, Busy = false };
        string path = AssetDatabase.GetAssetPath(tex);
        if (!IsBuiltin(tex) && !string.IsNullOrEmpty(path) && File.Exists(path))
        {
            var readable = new Texture2D(2, 2);
            if (readable.LoadImage(File.ReadAllBytes(path)))
            {
                stat = Measure(readable, uv, inner);
            }
            else
            {
                stat = new SpriteStat { Average = new Color(0.5f, 0.5f, 0.5f), Coverage = 1f, Busy = true };
            }
            Object.DestroyImmediate(readable);
        }
        StatCache[key] = stat;
        return stat;
    }

    private static SpriteStat Measure(Texture2D tex, Rect uv, Vector4 inner)
    {
        const int Samples = 48;
        float x0 = uv.x + uv.width * inner.x, x1 = uv.xMax - uv.width * inner.z;
        float y0 = uv.y + uv.height * inner.y, y1 = uv.yMax - uv.height * inner.w;

        Color sum = Color.clear;
        float sumAlpha = 0f, sumLum = 0f, sumLum2 = 0f;
        for (int iy = 0; iy < Samples; iy++)
        {
            for (int ix = 0; ix < Samples; ix++)
            {
                float u = Mathf.Lerp(x0, x1, (ix + 0.5f) / Samples);
                float v = Mathf.Lerp(y0, y1, (iy + 0.5f) / Samples);
                Color c = tex.GetPixelBilinear(u, v);
                sum += c * c.a;
                sumAlpha += c.a;
                float lum = Luminance(c);
                sumLum += lum * c.a;
                sumLum2 += lum * lum * c.a;
            }
        }

        if (sumAlpha < 0.001f) return new SpriteStat { Average = Color.white, Coverage = 0f, Busy = false };
        Color average = sum / sumAlpha;
        average.a = 1f;
        float mean = sumLum / sumAlpha;
        float deviation = Mathf.Sqrt(Mathf.Max(0f, sumLum2 / sumAlpha - mean * mean));
        return new SpriteStat
        {
            Average = average,
            Coverage = sumAlpha / (Samples * Samples),
            Busy = deviation > BusyLuminanceDeviation,
        };
    }

    // ---------------------------------------------------------------- 文字色と縁取り

    private static void EnsureLegible(Text text, Backdrop background, string where)
    {
        Color original = text.color;
        Color color = new Color(original.r, original.g, original.b, 1f);
        bool darkBackground = Luminance(background.Color) < DarkBackgroundLuminance;

        if (Contrast(color, background.Color) < MinContrast)
        {
            bool wantsGold = IsGold(color);
            Color replacement = darkBackground
                ? (wantsGold && Contrast(WafuPalette.Kin, background.Color) >= MinContrast ? WafuPalette.Kin : WafuPalette.Washi)
                : WafuPalette.Sumi;
            Debug.Log($"和風テーマ: {where}: {GetPath(text.transform)} の文字色を、背景（#{ColorUtility.ToHtmlStringRGB(background.Color)}）に合わせて " +
                      $"#{ColorUtility.ToHtmlStringRGB(replacement)} にしました（コントラスト {Contrast(color, background.Color):0.0} → {Contrast(replacement, background.Color):0.0}）。", text);
            color = replacement;
        }
        color.a = original.a;
        text.color = color;

        // 縁取りは文字と反対の明るさ（明るい文字には墨、暗い文字には和紙）
        bool lightText = Luminance(color) >= DarkBackgroundLuminance;
        Color edge = lightText ? new Color(WafuPalette.Sumi.r, WafuPalette.Sumi.g, WafuPalette.Sumi.b, 0.9f)
                               : new Color(WafuPalette.Washi.r, WafuPalette.Washi.g, WafuPalette.Washi.b, 0.85f);
        float size = text.resizeTextForBestFit ? text.resizeTextMaxSize : text.fontSize;
        float thickness = Mathf.Clamp(size / 24f, 1.5f, 3.5f);

        if (background.Busy || Contrast(color, background.Color) < OutlineContrast)
        {
            SetEffect<Outline>(text, new Vector2(thickness, -thickness));
        }
        Shadow effect = text.GetComponent<Shadow>();
        if (effect != null)
        {
            Undo.RecordObject(effect, "Wafu Theme");
            effect.effectColor = edge;
        }
    }

    private static Color Multiply(Color a, Color b) => new Color(a.r * b.r, a.g * b.g, a.b * b.b, 1f);

    /// <summary>相対輝度（WCAG）</summary>
    private static float Luminance(Color c)
    {
        return 0.2126f * Linear(c.r) + 0.7152f * Linear(c.g) + 0.0722f * Linear(c.b);
    }

    private static float Linear(float v) => v <= 0.03928f ? v / 12.92f : Mathf.Pow((v + 0.055f) / 1.055f, 2.4f);

    /// <summary>コントラスト比（1〜21。4.5 以上で読みやすい）</summary>
    private static float Contrast(Color a, Color b)
    {
        float la = Luminance(a), lb = Luminance(b);
        return (Mathf.Max(la, lb) + 0.05f) / (Mathf.Min(la, lb) + 0.05f);
    }
}
