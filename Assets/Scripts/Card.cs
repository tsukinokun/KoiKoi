using System;
using System.Threading;
using Cysharp.Threading.Tasks; // 🌟UniTaskのインポート
using UnityEngine;
using UnityEngine.Rendering;

public class Card : MonoBehaviour
{
    // このカードが持っているデータ
    public CardData Data { get; private set; }

    private Sprite _faceSprite;
    private Sprite _backSprite;
    private SpriteRenderer _sr; // 見た目用の子（Visual）の SpriteRenderer
    private SortingGroup _sortingGroup;

    private bool _isSelected = false;
    private Vector3 _originalLocalPos; // 選択解除時に戻る場所

    [Header("Glow Effect")]
    [SerializeField] private GameObject glowObject; // エフェクトオブジェクトをUnity上で紐付ける枠

    // 🌟 躍動感の演出。レイアウト側が動かすルートとぶつからないよう、すべて子の Visual にだけかける
    [Header("Juice - 移動")]
    [Tooltip("移動中に大きくなる量（0.12 = 最大12%）")]
    [SerializeField] private float moveLiftScale = 0.12f;
    [Tooltip("移動距離1あたりの弧の高さ")]
    [SerializeField] private float moveArcPerUnit = 0.08f;
    [SerializeField] private float moveArcMax = 0.6f;
    [Tooltip("進む方向へ傾く最大角度")]
    [SerializeField] private float moveTiltMax = 12f;
    [Tooltip("この距離以上の移動で、浮き・傾きが最大になる")]
    [SerializeField] private float moveFullJuiceDistance = 2.5f;

    [Header("Juice - めくり・着地")]
    [SerializeField] private float flipLiftScale = 0.15f;
    [Tooltip("着地で潰れる量")]
    [SerializeField] private float impactSquash = 0.18f;
    [SerializeField] private float impactDuration = 0.35f;
    [SerializeField] private float impactFrequency = 28f;
    [SerializeField] private float impactDamping = 12f;

    [Header("Juice - 手札")]
    [SerializeField] private float hoverLift = 0.18f;
    [SerializeField] private float hoverScale = 0.08f;
    [SerializeField] private float hoverSpeed = 10f;
    [SerializeField] private float selectBobAmplitude = 0.05f;
    [SerializeField] private float selectBobSpeed = 4f;

    private Transform _visual;

    // 演出の現在値（Update で Visual に合成する）
    private int _moveId;
    private float _moveLift;
    private float _moveArc;
    private float _moveTilt;
    private float _flipLift;
    private float _impactTime = -1f;
    private float _impactStrength;
    private bool _hoverTarget;
    private float _hover;

    // 🌟移動中かどうかを判定するフラグ（移動中にクリックされるのを防ぐなどの用途に）
    // 移動・めくり演出が重なっても、全部終わるまで「移動中」とみなすために実行中の数で管理する
    private int _activeTweenCount = 0;
    public bool IsMoving => _activeTweenCount > 0;

    // カードの描画順
    // （畳=0 ＜ 山札(裏向き)=10 ＜ 場札・獲得札(表向き)=20 ＜ 手札(表裏問わず)=25 ＜ 出した札・めくった札=30 ＜ カットイン=100 ＜ 各種ウィンドウ=150）
    private const int FaceDownSortingOrder = 10;
    private const int FaceUpSortingOrder = 20;
    private const int InHandSortingOrder = 25;
    private const int OnTopSortingOrder = 30;

    private bool _isFaceUp = false;
    private bool _isOnTop = false;
    private bool _isInHand = false;

    // カードがクリックされたことを通知するイベント（GameManagerへの直接参照を持たないための疎結合化）
    public static event Action<Card> Clicked;

    public void Initialize(CardData data, Sprite face, Sprite back)
    {
        this.Data = data;
        this._faceSprite = face;
        this._backSprite = back;

        EnsureVisual();

        // 🌟 場や手札のコンテナが持つSortingGroupに描画順を乗っ取られないようにする。
        //    これがないと「表向き/裏向き」の描画順が入れ物の中でしか効かなくなる。
        _sortingGroup = GetComponent<SortingGroup>();
        if (_sortingGroup != null) _sortingGroup.sortAtRoot = true;

        // 最初は山札なので裏向き
        SetFaceUp(false);

        // 初期状態（山札の中など）ではエフェクトを非表示にする
        SetGlow(false);
    }

    /// <summary>
    /// 見た目専用の子オブジェクト Visual を作り、ルートの SpriteRenderer と光のエフェクトをそこへ移す。
    /// 当たり判定はルートに残すので、演出で揺れてもクリック位置はずれない
    /// </summary>
    private void EnsureVisual()
    {
        if (_visual != null) return;

        SpriteRenderer rootSr = GetComponent<SpriteRenderer>();

        var visualGo = new GameObject("Visual");
        _visual = visualGo.transform;
        _visual.SetParent(transform, worldPositionStays: false);

        _sr = visualGo.AddComponent<SpriteRenderer>();
        if (rootSr != null)
        {
            _sr.sprite = rootSr.sprite;
            _sr.color = rootSr.color;
            _sr.sharedMaterial = rootSr.sharedMaterial;
            _sr.sortingLayerID = rootSr.sortingLayerID;
            _sr.sortingOrder = rootSr.sortingOrder;
            _sr.drawMode = rootSr.drawMode;
            _sr.size = rootSr.size;
            _sr.flipX = rootSr.flipX;
            _sr.flipY = rootSr.flipY;
            _sr.maskInteraction = rootSr.maskInteraction;
            rootSr.enabled = false;
        }

        if (glowObject != null)
        {
            glowObject.transform.SetParent(_visual, worldPositionStays: false);
        }
    }

    // 表裏を切り替える関数
    public void SetFaceUp(bool isFaceUp)
    {
        EnsureVisual();
        _sr.sprite = isFaceUp ? _faceSprite : _backSprite;

        _isFaceUp = isFaceUp;
        ApplySortingOrder();
    }

    /// <summary>
    /// 🌟出した札・めくった札を、既にある場札より手前に描画させる（移動・重ね演出の間だけ有効にする）
    /// </summary>
    public void SetOnTop(bool onTop)
    {
        _isOnTop = onTop;
        ApplySortingOrder();
    }

    private void OnTransformParentChanged()
    {
        _isInHand = transform.parent != null && transform.parent.GetComponent<HandView>() != null;
        ApplySortingOrder();
    }

    /// <summary>
    /// 表裏・手札にいるか・出した札かどうかから描画順を決める。
    /// </summary>
    private void ApplySortingOrder()
    {
        if (_sortingGroup == null) _sortingGroup = GetComponent<SortingGroup>();
        if (_sortingGroup == null) return;

        if (_isFaceUp && _isOnTop)
        {
            _sortingGroup.sortingOrder = OnTopSortingOrder;
        }
        else if (_isInHand)
        {
            // 相手の裏向き手札も含め、手札は常に場札より手前
            _sortingGroup.sortingOrder = InHandSortingOrder;
        }
        else
        {
            _sortingGroup.sortingOrder = _isFaceUp ? FaceUpSortingOrder : FaceDownSortingOrder;
        }
    }

    private void OnMouseDown()
    {
        // 🌟移動中はクリックを受け付けない（バグ防止）
        if (IsMoving) return;

        Debug.Log($"Card clicked: {Data.id}", this);
        Clicked?.Invoke(this);
    }

    private void OnMouseEnter()
    {
        _hoverTarget = IsInPlayerHand();
    }

    private void OnMouseExit()
    {
        _hoverTarget = false;
    }

    private bool IsInPlayerHand()
    {
        if (!_isInHand || !_isFaceUp) return false;
        HandView hand = transform.parent.GetComponent<HandView>();
        return hand != null && !hand.IsEnemy;
    }

    public void SetSelected(bool selected)
    {
        if (_isSelected == selected) return;

        _isSelected = selected;

        if (_isSelected)
        {
            // 選択されたら少し上にずらす
            _originalLocalPos = transform.localPosition;
            transform.localPosition += new Vector3(0, 0.3f, 0);
            _sr.color = Color.yellow; // 視覚的に分かりやすく色を変える（任意）
        }
        else
        {
            // 解除されたら元の位置に戻す
            transform.localPosition = _originalLocalPos;
            _sr.color = Color.white;
        }
    }

    public void SetGlow(bool active)
    {
        if (glowObject != null)
        {
            glowObject.SetActive(active);
        }
    }

    /// <summary>
    /// 🌟着地の「パチッ」：横に潰れて縦に伸び、ばねのように戻る。strength は 1 が普通、強くしたいときは大きく
    /// </summary>
    public void PlayImpact(float strength = 1f)
    {
        _impactTime = 0f;
        _impactStrength = strength;
    }

    /// <summary>
    /// 演出の値を合成して Visual に反映する（ルートの位置・回転・スケールには触らない）
    /// </summary>
    private void Update()
    {
        if (_visual == null) return;

        if (_hoverTarget && !IsInPlayerHand()) _hoverTarget = false;
        _hover = Mathf.MoveTowards(_hover, _hoverTarget ? 1f : 0f, hoverSpeed * Time.deltaTime);
        float hover = Mathf.SmoothStep(0f, 1f, _hover);

        float squash = 0f;
        if (_impactTime >= 0f)
        {
            _impactTime += Time.deltaTime;
            if (_impactTime >= impactDuration)
            {
                _impactTime = -1f;
            }
            else
            {
                squash = impactSquash * _impactStrength
                         * Mathf.Exp(-_impactTime * impactDamping)
                         * Mathf.Cos(_impactTime * impactFrequency);
            }
        }

        float bob = _isSelected ? Mathf.Sin(Time.time * selectBobSpeed) * selectBobAmplitude : 0f;

        // 弧は画面の上方向に描く（手札の扇の傾きやルートのスケールに左右されないよう、ワールドの上をローカルへ直す）
        Vector3 arcLocal = _moveArc != 0f ? transform.InverseTransformVector(Vector3.up * _moveArc) : Vector3.zero;
        arcLocal.z = 0f;

        _visual.localPosition = new Vector3(0f, hover * hoverLift + bob, 0f) + arcLocal;

        float lift = 1f + hover * hoverScale + _moveLift + _flipLift;
        _visual.localScale = new Vector3(lift * (1f + squash), lift * (1f - squash), 1f);
        _visual.localRotation = Quaternion.Euler(0f, 0f, _moveTilt);
    }

    /// <summary>
    /// 🌟くるっと回転してめくるアニメーション（0°→90°でスプライトを差し替え→0°に戻す）。めくる間は少し浮く
    /// </summary>
    public async UniTask FlipAsync(bool isFaceUp, float duration, CancellationToken cancellationToken = default)
    {
        _activeTweenCount++;
        try
        {
            float half = duration / 2f;

            float elapsed = 0f;
            while (elapsed < half)
            {
                cancellationToken.ThrowIfCancellationRequested();
                elapsed += Time.deltaTime;
                float p = Mathf.Clamp01(elapsed / half);
                transform.localRotation = Quaternion.Euler(0f, Mathf.SmoothStep(0f, 90f, p), 0f);
                _flipLift = flipLiftScale * Mathf.Sin(p * 0.5f * Mathf.PI);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
            transform.localRotation = Quaternion.Euler(0f, 90f, 0f);

            SetFaceUp(isFaceUp);

            elapsed = 0f;
            while (elapsed < half)
            {
                cancellationToken.ThrowIfCancellationRequested();
                elapsed += Time.deltaTime;
                float p = Mathf.Clamp01(elapsed / half);
                transform.localRotation = Quaternion.Euler(0f, Mathf.SmoothStep(90f, 0f, p), 0f);
                _flipLift = flipLiftScale * Mathf.Cos(p * 0.5f * Mathf.PI);
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }
            transform.localRotation = Quaternion.identity;
            PlayImpact(0.5f);
        }
        finally
        {
            _flipLift = 0f;
            _activeTweenCount--;
        }
    }

    /// <summary>
    /// 🌟指定した世界座標（World Position）へ、投げたように移動させる非同期関数
    /// </summary>
    /// <param name="targetWorldPosition">移動先のワールド座標</param>
    /// <param name="duration">移動にかける時間（秒）</param>
    /// <param name="cancellationToken">GameObjectが破棄された時にタスクを安全に止めるためのトークン</param>
    public UniTask MoveToPositionAsync(Vector3 targetWorldPosition, float duration, CancellationToken cancellationToken = default)
    {
        return MoveAsync(targetWorldPosition, isLocal: false, duration, cancellationToken);
    }

    /// <summary>
    /// 🌟指定したローカル座標（Local Position）へ、投げたように移動させる非同期関数
    /// </summary>
    public UniTask MoveToLocalPositionAsync(Vector3 targetLocalPosition, float duration, CancellationToken cancellationToken = default)
    {
        return MoveAsync(targetLocalPosition, isLocal: true, duration, cancellationToken);
    }

    private async UniTask MoveAsync(Vector3 target, bool isLocal, float duration, CancellationToken cancellationToken)
    {
        // 移動が重なったときは、最後に始まった移動だけが演出の値を持つ
        int id = ++_moveId;
        _activeTweenCount++;
        try
        {
            Vector3 start = isLocal ? transform.localPosition : transform.position;

            // 移動の大きさ（ワールド換算）に応じて、浮き・弧・傾きの強さを決める
            Vector3 worldDelta = isLocal && transform.parent != null
                ? transform.parent.TransformVector(target - start)
                : target - start;
            float distance = worldDelta.magnitude;
            float juice = moveFullJuiceDistance > 0f ? Mathf.Clamp01(distance / moveFullJuiceDistance) : 1f;
            float arcHeight = Mathf.Min(moveArcMax, distance * moveArcPerUnit);
            float tiltDir = Mathf.Abs(worldDelta.x) > 0.01f ? -Mathf.Sign(worldDelta.x) : 0f;
            float tiltAmount = tiltDir * moveTiltMax * Mathf.Clamp01(Mathf.Abs(worldDelta.x) / moveFullJuiceDistance);

            float elapsedTime = 0f;
            while (elapsedTime < duration)
            {
                // 途中でゲーム終了やシーン遷移、オブジェクト破棄があったら安全に抜ける
                cancellationToken.ThrowIfCancellationRequested();

                elapsedTime += Time.deltaTime;
                float raw = Mathf.Clamp01(elapsedTime / duration);

                // 出だしが速く、着地で柔らかく止まる（EaseOutCubic）
                float eased = 1f - Mathf.Pow(1f - raw, 3f);
                Vector3 pos = Vector3.LerpUnclamped(start, target, eased);
                if (isLocal) transform.localPosition = pos;
                else transform.position = pos;

                if (id == _moveId)
                {
                    float hump = Mathf.Sin(raw * Mathf.PI);
                    _moveLift = moveLiftScale * juice * hump;
                    _moveArc = arcHeight * hump;
                    // 前半で進む方向へ傾き、後半で起き上がる
                    _moveTilt = tiltAmount * Mathf.Sin(raw * Mathf.PI) * (1f - raw);
                }

                // Unityの通常のUpdateタイミングまで1フレーム待機
                await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
            }

            // 最後に確実に目標座標に合わせる
            if (isLocal) transform.localPosition = target;
            else transform.position = target;
        }
        finally
        {
            if (id == _moveId)
            {
                _moveLift = 0f;
                _moveArc = 0f;
                _moveTilt = 0f;
            }
            _activeTweenCount--;
        }
    }
}
