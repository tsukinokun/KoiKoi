using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 上がったときに、キャラの顔を大きく出して大げさに喜ばせる演出。
/// 回る後光・金の円・丸く切り抜いた顔・吹き出し・紙吹雪をコードで組み立てる（シーンの編集はいらない）。
/// 画像は Resources/UI/Victory（Tools/generate_ui.py で作り直せる）
/// </summary>
public class VictoryCharacterView : MonoBehaviour
{
    private const string SpriteDir = "UI/Victory/";

    private const float EnterDuration = 0.35f;
    private const float ExitDuration = 0.2f;
    private const float HopPeriod = 0.55f;
    private const int ConfettiCount = 36;

    // 顔の大きさ（親の高さに対する割合）と、置く位置（親の中の割合。左寄り）
    private const float FaceSizeRatio = 0.55f;
    private static readonly Vector2 AnchorPoint = new Vector2(0.24f, 0.47f);

    private static readonly Color Sumi = new Color(0.169f, 0.129f, 0.094f, 1f);

    private class Piece
    {
        public RectTransform Rect;
        public Vector2 Position;
        public float FallSpeed;
        public float SwayAmount;
        public float SwaySpeed;
        public float SwayPhase;
        public float SpinSpeed;
    }

    private RectTransform _root;
    private CanvasGroup _group;
    private RectTransform _anchor;
    private RectTransform _rays;
    private Image _raysImage;
    private RectTransform _bouncer;
    private Image _face;
    private RectTransform _bubble;
    private Text _bubbleText;
    private RectTransform _confettiLayer;
    private readonly List<Piece> _pieces = new List<Piece>();

    private float _faceSize;
    private float _time;
    private float _exitTime = -1f;

    /// <summary>親（カットインのキャンバス内）の中に演出一式を作る</summary>
    public static VictoryCharacterView Create(RectTransform parent, Font font)
    {
        var go = new GameObject("VictoryCharacter", typeof(RectTransform), typeof(CanvasGroup));
        go.transform.SetParent(parent, worldPositionStays: false);
        var view = go.AddComponent<VictoryCharacterView>();
        view.Build(font);
        go.SetActive(false);
        return view;
    }

    /// <summary>顔とセリフを入れて、登場させる</summary>
    public void Play(Sprite faceSprite, string line)
    {
        gameObject.SetActive(true);

        _face.sprite = faceSprite;
        _bubbleText.text = line;
        _bubble.gameObject.SetActive(!string.IsNullOrEmpty(line));

        _time = 0f;
        _exitTime = -1f;
        _group.alpha = 1f;
        LayoutForParent();
        ResetConfetti(scatter: true);
        Apply();
    }

    /// <summary>小さくなりながら消える</summary>
    public void Hide()
    {
        if (!gameObject.activeSelf || _exitTime >= 0f) return;
        _exitTime = 0f;
    }

    // ---------------------------------------------------------------- 組み立て

    private void Build(Font font)
    {
        _root = (RectTransform)transform;
        Stretch(_root);
        _group = GetComponent<CanvasGroup>();
        _group.blocksRaycasts = false;
        _group.interactable = false;

        _anchor = NewRect("Anchor", _root);

        _rays = NewRect("Rays", _anchor);
        _raysImage = AddImage(_rays, LoadSprite("RayBurst"));

        _bouncer = NewRect("Bouncer", _anchor);

        RectTransform maskRect = NewRect("FaceMask", _bouncer);
        Image maskImage = AddImage(maskRect, LoadSprite("CircleMask"));
        maskRect.gameObject.AddComponent<Mask>().showMaskGraphic = false;
        maskImage.raycastTarget = false;

        RectTransform faceRect = NewRect("Face", maskRect);
        _face = AddImage(faceRect, null);
        _face.preserveAspect = true;

        RectTransform ring = NewRect("Ring", _bouncer);
        AddImage(ring, LoadSprite("MedallionRing"));

        _bubble = NewRect("Bubble", _anchor);
        AddImage(_bubble, LoadSprite("SpeechBubble"));
        RectTransform textRect = NewRect("Line", _bubble);
        textRect.anchorMin = new Vector2(0.06f, 0.3f);
        textRect.anchorMax = new Vector2(0.94f, 0.94f);
        textRect.offsetMin = textRect.offsetMax = Vector2.zero;
        _bubbleText = textRect.gameObject.AddComponent<Text>();
        _bubbleText.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        _bubbleText.fontStyle = FontStyle.Bold;
        _bubbleText.alignment = TextAnchor.MiddleCenter;
        _bubbleText.color = Sumi;
        _bubbleText.raycastTarget = false;
        _bubbleText.resizeTextForBestFit = true;
        _bubbleText.resizeTextMinSize = 10;

        _confettiLayer = NewRect("Confetti", _root);
        Stretch(_confettiLayer);
        Sprite gold = LoadSprite("Confetti");
        Sprite petal = LoadSprite("Sakura");
        for (int i = 0; i < ConfettiCount; i++)
        {
            RectTransform r = NewRect("Piece", _confettiLayer);
            AddImage(r, i % 3 == 0 ? gold : petal);
            _pieces.Add(new Piece { Rect = r });
        }
    }

    private void LayoutForParent()
    {
        var parent = (RectTransform)_root.parent;
        float height = parent.rect.height > 0f ? parent.rect.height : 1080f;
        _faceSize = height * FaceSizeRatio;
        float s = _faceSize;

        _anchor.anchorMin = _anchor.anchorMax = AnchorPoint;
        _anchor.sizeDelta = new Vector2(s, s);

        _rays.sizeDelta = new Vector2(s * 1.9f, s * 1.9f);
        _bouncer.sizeDelta = new Vector2(s, s);
        _bouncer.Find("FaceMask").GetComponent<RectTransform>().sizeDelta = new Vector2(s * 0.92f, s * 0.92f);
        // アイコンの枠が見えないよう、顔は丸い型より少し大きく出す
        _face.rectTransform.sizeDelta = new Vector2(s * 1.08f, s * 1.08f);
        _bouncer.Find("Ring").GetComponent<RectTransform>().sizeDelta = new Vector2(s * 1.02f, s * 1.02f);

        _bubble.sizeDelta = new Vector2(s * 0.95f, s * 0.475f);
        _bubble.anchoredPosition = new Vector2(s * 0.62f, s * 0.55f);
        _bubbleText.fontSize = Mathf.RoundToInt(s * 0.15f);
        _bubbleText.resizeTextMaxSize = _bubbleText.fontSize;

        foreach (Piece p in _pieces)
        {
            float size = s * Random.Range(0.06f, 0.1f);
            p.Rect.sizeDelta = new Vector2(size, size);
        }
    }

    // ---------------------------------------------------------------- 動き

    private void Update()
    {
        _time += Time.deltaTime;

        if (_exitTime >= 0f)
        {
            _exitTime += Time.deltaTime;
            if (_exitTime >= ExitDuration)
            {
                gameObject.SetActive(false);
                return;
            }
        }

        UpdateConfetti(Time.deltaTime);
        Apply();
    }

    private void Apply()
    {
        float s = _faceSize;
        float t = _time;
        var parent = (RectTransform)_root.parent;
        float parentWidth = parent.rect.width > 0f ? parent.rect.width : 1920f;

        // 登場：画面の外から飛び込み、大きめから弾んで落ち着く
        float enter = Mathf.Clamp01(t / EnterDuration);
        float slide = Mathf.LerpUnclamped(-parentWidth * 0.45f, 0f, EaseOutBack(enter));
        float boing = 1f + 0.25f * Mathf.Exp(-t * 7f) * Mathf.Cos(t * 16f);

        // ループ：ぴょんぴょん跳ねて、着地で潰れる。首を少しかしげる
        float hopPhase = Mathf.Repeat(t, HopPeriod) / HopPeriod;
        float hop = enter >= 1f ? Mathf.Abs(Mathf.Sin(hopPhase * Mathf.PI)) * s * 0.08f : 0f;
        float squash = enter >= 1f ? 0.09f * Mathf.Exp(-hopPhase * 10f) : 0f;
        float tilt = Mathf.Sin(t * 3.2f) * 6f;

        // 退場：小さくなりながら消える
        float exit = _exitTime >= 0f ? Mathf.Clamp01(_exitTime / ExitDuration) : 0f;
        float exitScale = 1f - 0.4f * exit;
        _group.alpha = 1f - exit;

        _anchor.anchoredPosition = new Vector2(slide, 0f);
        _anchor.localScale = Vector3.one * boing * exitScale;

        _bouncer.anchoredPosition = new Vector2(0f, hop);
        _bouncer.localScale = new Vector3(1f + squash, 1f - squash, 1f);
        _bouncer.localRotation = Quaternion.Euler(0f, 0f, tilt);

        // 後光：広がりながら現れ、ゆっくり回って脈打つ
        float rayIn = Mathf.Clamp01(t / (EnterDuration * 1.5f));
        _rays.localRotation = Quaternion.Euler(0f, 0f, -t * 25f);
        _rays.localScale = Vector3.one * (Mathf.Lerp(0.4f, 1f, EaseOutBack(rayIn)) + 0.05f * Mathf.Sin(t * 6f));
        Color rc = _raysImage.color;
        rc.a = rayIn;
        _raysImage.color = rc;

        // 吹き出し：少し遅れてポンと出て、ゆらゆら揺れる
        float pop = Mathf.Clamp01((t - 0.15f) / 0.25f);
        _bubble.localScale = Vector3.one * EaseOutBack(pop);
        _bubble.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 4f) * 3f);
    }

    private void ResetConfetti(bool scatter)
    {
        foreach (Piece p in _pieces) Respawn(p, scatter);
    }

    private void Respawn(Piece p, bool scatter)
    {
        Rect area = _confettiLayer.rect;
        float x = Random.Range(area.xMin, area.xMax);
        // 最初は画面の上の方にばらまき、2回目以降は画面の上の外から降らせる
        float y = scatter ? Random.Range(area.center.y, area.yMax + area.height * 0.3f) : area.yMax + Random.Range(10f, area.height * 0.2f);
        p.Position = new Vector2(x, y);
        p.FallSpeed = Random.Range(0.35f, 0.6f) * area.height;
        p.SwayAmount = Random.Range(0.01f, 0.03f) * area.width;
        p.SwaySpeed = Random.Range(2f, 4f);
        p.SwayPhase = Random.Range(0f, Mathf.PI * 2f);
        p.SpinSpeed = Random.Range(-360f, 360f);
    }

    private void UpdateConfetti(float dt)
    {
        Rect area = _confettiLayer.rect;
        foreach (Piece p in _pieces)
        {
            p.Position.y -= p.FallSpeed * dt;
            if (p.Position.y < area.yMin - 50f && _exitTime < 0f) Respawn(p, scatter: false);

            float sway = Mathf.Sin(_time * p.SwaySpeed + p.SwayPhase) * p.SwayAmount;
            p.Rect.anchoredPosition = new Vector2(p.Position.x + sway, p.Position.y);
            p.Rect.localRotation = Quaternion.Euler(0f, 0f, _time * p.SpinSpeed);
        }
    }

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f;
        const float c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    // ---------------------------------------------------------------- 部品

    private static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, worldPositionStays: false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        return rect;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private static Image AddImage(RectTransform rect, Sprite sprite)
    {
        Image image = rect.gameObject.AddComponent<Image>();
        image.sprite = sprite;
        image.raycastTarget = false;
        return image;
    }

    private static Sprite LoadSprite(string name)
    {
        // 取り込み設定（Sprite か Texture か）に左右されないよう、テクスチャから作る
        Texture2D tex = Resources.Load<Texture2D>(SpriteDir + name);
        if (tex == null)
        {
            Debug.LogWarning($"VictoryCharacterView: Resources/{SpriteDir}{name} が見つかりません。");
            return null;
        }
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
    }
}
