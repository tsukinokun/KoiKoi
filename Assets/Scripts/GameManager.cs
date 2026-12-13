using System;
using System.Collections.Generic;
using UnityEngine;
using System.Linq;
using Cysharp.Threading.Tasks;
using System.Threading;
using UnityEngine.SceneManagement;

public class GameManager : MonoBehaviour
{
    private TurnState _currentState = TurnState.PlayerTurn;

    [Header("Deck Controller")]
    public DeckController deckController;

    [Header("Hand & Field Views")]
    public HandView playerHandView;
    public HandView enemyHandView;
    public FieldView fieldView;

    [Header("Captured Area Views")]
    public CapturedAreaView playerCapturedView;
    public CapturedAreaView enemyCapturedView;

    // 現在選択されているカードの参照
    private Card _currentSelectedCard;

    // 山札めくりで複数一致した際に、プレイヤーの選択待ちとなっている候補場札と選択結果
    private List<Card> _pendingDeckMatchCandidates;
    private Card _selectedDeckMatchFieldCard;

    [Header("Koi-Koi UI")]
    [SerializeField] private GameObject koiKoiChoicePanel;

    [Header("Presentation")]
    [SerializeField] private AudioManager audioManager;
    [SerializeField] private CutInPresenter cutInPresenter;
    [SerializeField] private YakuWindowManager yakuWindowManager;
    [SerializeField] private ScoreLedger scoreLedger;
    [SerializeField] private AnnouncementPresenter announcementPresenter;

    [Header("Initial Deal Settings")]
    [SerializeField] private int initialHandCount = 8;  // お互いの初期手札枚数
    [SerializeField] private int initialFieldCount = 8; // 初期場札枚数

    [Header("Timing Settings")]
    [SerializeField] private float deckDrawAnticipationDelay = 0.8f; // 山札をめくる直前の「溜め」
    [SerializeField] private float deckFlipDuration = 0.3f;          // 山札のカードがくるっとめくれる演出時間
    [SerializeField] private float deckCardRevealDelay = 1.0f;       // めくったカードを見せる時間
    [SerializeField] private float fieldRearrangeDelay = 0.8f;       // 場札整列後、役判定に移るまでの間
    [SerializeField] private float captureOverlapDuration = 0.5f;    // 獲得時に重なるまでのアニメーション時間
    [SerializeField] private float captureOverlapBuffer = 0.05f;     // 重なりアニメ完了を確実に待つための余裕時間
    [SerializeField] private float captureAreaMoveFallbackDuration = 0.4f; // 獲得エリアViewが未設定の場合のフォールバック
    [SerializeField] private float npcThinkDelay = 1.5f;             // NPCが「考えている」演出時間
    [SerializeField] private float npcDiscardDelay = 0.4f;           // NPCが場に捨てた後の間
    [SerializeField] private float dealSettleDelay = 0.6f;           // 配り終えてから手役・配り直しを判定するまでの間
    [SerializeField] private float announcementDuration = 1.4f;      // 告知（親決め・配り直し・手役）を見せる時間
    [SerializeField] private float dealerCardMoveDuration = 0.4f;    // 親決めの札を中央へ動かす時間
    [SerializeField] private Vector3 dealerCardOffset = new Vector3(0f, 2.1f, 0f); // 親決めの札を場の中心から上下にずらす量（告知の帯と重ならない位置）
    [SerializeField] private float dealInterval = 0.05f;             // 配札で1枚ずつ飛ばす間隔

    [Header("Juice")]
    [SerializeField] private float hikariShakeDuration = 0.2f;       // 光札を取ったときのカメラの揺れ時間
    [SerializeField] private float hikariShakeStrength = 0.12f;      // 光札を取ったときのカメラの揺れ幅

    [Header("Capture Animation")]
    [SerializeField] private Vector3 captureOverlapOffset = new Vector3(0.15f, -0.15f, -0.05f);

    [Header("Debug（エディタと Development Build でのみ有効）")]
    [Tooltip("配る札を指定して、手四・くっつき・場札の配り直し・敵の親などを再現する")]
    [SerializeField] private DebugDealPreset debugDealPreset = DebugDealPreset.None;

    // 場札に同じ月が4枚そろい続けた場合の配り直しの上限（無限ループ防止）
    private const int MaxRedealCount = 10;

    // 次のターンへ進むためのコールバック保持用
    private System.Action _onFlowCompleteCallback;

    // こいこい後に役が更新されたかを判定するための得点記録
    private int _playerLastTotalPoints = 0;
    private int _enemyLastTotalPoints = 0;

    private int _tempCurrentPoints = 0;

    // この局でこいこいしたか（相手がこいこい中に上がると、こいこい返しで2倍になる）
    private bool _playerCalledKoiKoi;
    private bool _enemyCalledKoiKoi;

    // 敵AI（タイトルで選んだ強さで思考する）
    private NpcBrain _npcBrain;

    // オブジェクトが破棄された時に非同期処理を安全に止めるためのトークン
    private CancellationToken _destroyToken;

    // 局が変わった時に、前の局の非同期処理（上がり後に残る待機など）を止めるためのトークン
    private CancellationTokenSource _roundCts;
    private CancellationToken _roundToken;

    private void OnEnable()
    {
        Card.Clicked += OnCardSelected;
    }

    private void OnDisable()
    {
        Card.Clicked -= OnCardSelected;
    }

    private void OnDestroy()
    {
        _roundCts?.Cancel();
        _roundCts?.Dispose();
    }

    void Start()
    {
        _destroyToken = this.GetCancellationTokenOnDestroy();

        if (koiKoiChoicePanel != null) koiKoiChoicePanel.SetActive(false);

        GameSession.TotalRounds = Mathf.Max(1, GameSession.TotalRounds);
        GameSession.CurrentRound = Mathf.Clamp(GameSession.CurrentRound, 1, GameSession.TotalRounds);

        _npcBrain = new NpcBrain(GameSession.Difficulty, new System.Random());
        Debug.Log($"敵の強さ: {GameSession.Difficulty}");

        UpdateScoreLedger();

        StartRoundAsync().Forget();
    }

    /// <summary>
    /// 1局（ラウンド）分の対局を初期化して開始する。複数局の対局モードでは局が変わるたびに呼び直す
    /// </summary>
    private async UniTaskVoid StartRoundAsync()
    {
        _roundCts?.Cancel();
        _roundCts?.Dispose();
        _roundCts = CancellationTokenSource.CreateLinkedTokenSource(_destroyToken);
        _roundToken = _roundCts.Token;
        CancellationToken ct = _roundToken;
        _onFlowCompleteCallback = null;

        // 配り終えて先手が決まるまでは操作を受け付けない
        _currentState = TurnState.CheckingMatch;
        _playerLastTotalPoints = 0;
        _enemyLastTotalPoints = 0;
        _playerCalledKoiKoi = false;
        _enemyCalledKoiKoi = false;

        ClearBoard();

        // 1️⃣ 最初の局だけ、札を引いて親（先手）を決める
        if (!GameSession.DealerDecided)
        {
            await DecideDealerAsync(ct);
            GameSession.DealerDecided = true;
        }
        UpdateStatusBadges();

        // 2️⃣ 配る。場札に同じ月が4枚そろったら配り直す（デバッグ指定は最初の配りにだけ使う）
        for (int dealCount = 0; ; dealCount++)
        {
            deckController.InitializeDeck();
            if (dealCount == 0) ApplyDebugDealOrder();
            await DealInitialCardsAsync(ct);

            await UniTask.Delay(TimeSpan.FromSeconds(dealSettleDelay), cancellationToken: ct);

            bool needsRedeal = fieldView != null && KoiKoiRules.HasFourOfAMonth(fieldView.Cards.Select(c => c.Data));
            if (!needsRedeal || dealCount >= MaxRedealCount) break;

            await AnnounceAsync("場札に同じ月が4枚そろったので、配り直します", ct);
            ClearBoard();
        }

        // 3️⃣ 手四・くっつきがあれば、その場で上がり（両方にあれば親が優先）
        if (await TrySettleHandYakuAsync(ct)) return;

        // 4️⃣ 親から打ち始める
        if (GameSession.PlayerIsDealer)
        {
            _currentState = TurnState.PlayerTurn;
            HighlightMatchableCards();
        }
        else
        {
            _currentState = TurnState.NPCTurn;
            NPCTurnRoutineAsync().Forget();
        }
    }

    private void ClearBoard()
    {
        // 前局のカードが残っていればすべて破棄してからボードをリセットする
        playerHandView?.Clear();
        enemyHandView?.Clear();
        fieldView?.Clear();
        playerCapturedView?.Clear();
        enemyCapturedView?.Clear();
    }

    /// <summary>
    /// お互いに山札から1枚ずつ引き、月が早いほうを親にする。同じ月なら引き直す
    /// </summary>
    private async UniTask DecideDealerAsync(CancellationToken ct)
    {
        Vector3 center = fieldView != null ? fieldView.transform.position : Vector3.zero;

        while (true)
        {
            deckController.InitializeDeck();
            if (ActiveDebugPreset != DebugDealPreset.None)
            {
                deckController.ForceDrawOrder(KoiKoiRules.BuildDebugDealerDrawOrder(ActiveDebugPreset));
            }

            Card playerCard = deckController.DrawCard();
            Card enemyCard = deckController.DrawCard();
            try
            {
                playerCard.SetOnTop(true);
                enemyCard.SetOnTop(true);

                await UniTask.WhenAll(
                    playerCard.MoveToPositionAsync(center - dealerCardOffset, dealerCardMoveDuration, ct),
                    enemyCard.MoveToPositionAsync(center + dealerCardOffset, dealerCardMoveDuration, ct));
                SoundSystem.Play(Sfx.CardFlip);
                await UniTask.WhenAll(
                    playerCard.FlipAsync(true, deckFlipDuration, ct),
                    enemyCard.FlipAsync(true, deckFlipDuration, ct));
                await UniTask.Delay(TimeSpan.FromSeconds(deckCardRevealDelay), cancellationToken: ct);

                int playerMonth = playerCard.Data.month;
                int enemyMonth = enemyCard.Data.month;
                if (playerMonth == enemyMonth)
                {
                    await AnnounceAsync($"どちらも{playerMonth}月なので、引き直します", ct);
                    continue;
                }

                GameSession.PlayerIsDealer = playerMonth < enemyMonth;
                string dealer = GameSession.PlayerIsDealer ? "あなた" : "相手";
                await AnnounceAsync($"あなた {playerMonth}月 / 相手 {enemyMonth}月\n{dealer}が親（先手）です", ct);
                return;
            }
            finally
            {
                // 引いた札は使わない（この後の InitializeDeck で48枚を作り直す）
                if (playerCard != null) Destroy(playerCard.gameObject);
                if (enemyCard != null) Destroy(enemyCard.gameObject);
            }
        }
    }

    /// <summary>
    /// 配られた手札に手四・くっつきがあれば、6文で上がりにする。上がった場合は true
    /// </summary>
    private async UniTask<bool> TrySettleHandYakuAsync(CancellationToken ct)
    {
        HandYaku playerYaku = KoiKoiRules.DetectHandYaku(playerHandView.Cards.Select(c => c.Data));
        HandYaku enemyYaku = KoiKoiRules.DetectHandYaku(enemyHandView.Cards.Select(c => c.Data));
        if (playerYaku == HandYaku.None && enemyYaku == HandYaku.None) return false;

        bool playerWins = playerYaku != HandYaku.None && (enemyYaku == HandYaku.None || GameSession.PlayerIsDealer);
        HandYaku yaku = playerWins ? playerYaku : enemyYaku;
        string yakuName = KoiKoiRules.HandYakuName(yaku);

        // 敵の手役は、手札を表に返して見せる
        if (!playerWins)
        {
            foreach (Card card in enemyHandView.Cards) card.SetFaceUp(true);
        }

        if (playerWins) audioManager?.PlayPlayerAgariVoice();
        else audioManager?.PlayEnemyAgariVoice();

        await AnnounceAsync($"{(playerWins ? "あなた" : "相手")}の{yakuName}！", ct);
        await ShowSettlementAsync(new List<string> { $"{yakuName}  {KoiKoiRules.HandYakuPoints}文" }, KoiKoiRules.HandYakuPoints);

        EndRound(isDraw: false, isPlayerWinner: playerWins, points: KoiKoiRules.HandYakuPoints);
        return true;
    }

    private async UniTask AnnounceAsync(string message, CancellationToken ct)
    {
        Debug.Log($"[告知] {message.Replace("\n", " ")}");
        SoundSystem.Play(Sfx.Announce);
        if (announcementPresenter != null)
        {
            await announcementPresenter.ShowAsync(message, announcementDuration, ct);
        }
    }

    private async UniTask ShowSettlementAsync(List<string> lines, int total)
    {
        if (yakuWindowManager == null) return;

        var tcs = new UniTaskCompletionSource();
        yakuWindowManager.ShowSettlement(lines, total, () => tcs.TrySetResult());
        await tcs.Task;
    }

    private void UpdateStatusBadges()
    {
        scoreLedger?.SetStatus(GameSession.PlayerIsDealer, _playerCalledKoiKoi, _enemyCalledKoiKoi);
    }

    private DebugDealPreset ActiveDebugPreset
    {
        get
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            return debugDealPreset;
#else
            return DebugDealPreset.None;
#endif
        }
    }

    private void ApplyDebugDealOrder()
    {
        DebugDealPreset preset = ActiveDebugPreset;
        if (preset == DebugDealPreset.None || deckController == null) return;

        List<string> order = KoiKoiRules.BuildDebugDrawOrder(
            preset, deckController.RemainingCardData, initialHandCount, initialFieldCount);
        if (order == null) return;

        Debug.LogWarning($"[Debug] 配る札を {preset} 用に並べ替えます。");
        deckController.ForceDrawOrder(order);
    }

    private async UniTask DealInitialCardsAsync(CancellationToken ct)
    {
        SoundSystem.Play(Sfx.CardDeal);

        // 1️⃣ まずはお互いの手札を初期枚数ずつ交互に、山札から1枚ずつ飛ばして配る
        for (int i = 0; i < initialHandCount; i++)
        {
            Card playerCard = deckController.DrawCard();
            playerHandView.AddCard(playerCard, isFaceUp: true);
            await UniTask.Delay(TimeSpan.FromSeconds(dealInterval), cancellationToken: ct);

            Card enemyCard = deckController.DrawCard();
            enemyHandView.AddCard(enemyCard, isFaceUp: false);
            await UniTask.Delay(TimeSpan.FromSeconds(dealInterval), cancellationToken: ct);
        }

        // 2️⃣ 初期場札を配る
        for (int i = 0; i < initialFieldCount; i++)
        {
            Card fieldCard = deckController.DrawCard();
            if (fieldView != null)
            {
                fieldView.AddCard(fieldCard, isFaceUp: true);
            }
            await UniTask.Delay(TimeSpan.FromSeconds(dealInterval), cancellationToken: ct);
        }
    }

    public void OnCardSelected(Card clickedCard)
    {
        if (clickedCard == null) return;

        // 役一覧を開いている間は札を操作できない
        if (YakuListPanel.IsOpen) return;

        // --- 山札めくりで複数一致した場札の選択待ち中の場合 ---
        if (_currentState == TurnState.SelectingDeckMatch)
        {
            if (fieldView != null && clickedCard.transform.parent == fieldView.transform
                && _pendingDeckMatchCandidates != null && _pendingDeckMatchCandidates.Contains(clickedCard))
            {
                audioManager?.PlayPlayerVoice();
                _selectedDeckMatchFieldCard = clickedCard;
            }
            return;
        }

        if (_currentState != TurnState.PlayerTurn) return;
        if (clickedCard.Data == null) return;

        Transform currentParent = clickedCard.transform.parent;

        // --- プレイヤーの手札がクリックされた場合 ---
        if (playerHandView != null && currentParent == playerHandView.transform)
        {
            // すでに選択されている手札を「もう一度クリック」した場合
            if (_currentSelectedCard == clickedCard)
            {
                audioManager?.PlayPlayerVoice();
                ExecuteAutoCapture(clickedCard);
                return;
            }

            // まだ何も選択していない、または別の手札を選択した場合
            if (_currentSelectedCard != null) _currentSelectedCard.SetSelected(false);

            _currentSelectedCard = clickedCard;
            _currentSelectedCard.SetSelected(true);
            SoundSystem.Play(Sfx.CardSelect);

            // 【親切設計】手札を1回クリックした時点で、どの場札が取れるかを光らせる
            HighlightMatchingFieldCards(clickedCard.Data.month);
        }
        // --- 選択中に場札がクリックされた場合 ---
        else if (fieldView != null && currentParent == fieldView.transform && _currentSelectedCard != null)
        {
            if (_currentSelectedCard.Data == null)
            {
                _currentSelectedCard.SetSelected(false);
                _currentSelectedCard = null;
                return;
            }

            // クリックした場札が、選択中の手札と同じ月の場合のみ獲得
            if (_currentSelectedCard.Data.month == clickedCard.Data.month)
            {
                audioManager?.PlayPlayerVoice();

                Card hand = _currentSelectedCard;
                _currentSelectedCard = null;

                // 選択状態を解除
                hand.SetSelected(false);

                // 🌟 場に3枚出ている特殊パターンのチェック
                List<Card> matchingFieldCards = GetMatchingFieldCards(hand.Data.month);
                if (matchingFieldCards.Count == 3)
                {
                    // 3枚総取りルート
                    CollectCardsAsync(hand, matchingFieldCards, true).Forget();
                }
                else
                {
                    // 通常の1枚選択ルート
                    CollectCardsAsync(hand, new List<Card> { clickedCard }, true).Forget();
                }

                ClearAllFieldGlows();
                ClearAllHandGlows();
            }
        }
    }

    /// <summary>
    /// 手札のダブルクリック時に、一致する場札の枚数に応じて自動獲得、または選択待ちを行う処理
    /// </summary>
    private void ExecuteAutoCapture(Card clickedHandCard)
    {
        List<Card> matchingFieldCards = GetMatchingFieldCards(clickedHandCard.Data.month);

        // パターン特例：取れるカードが「3枚」の場合 → 3枚すべてを総取りする
        if (matchingFieldCards.Count == 3)
        {
            Debug.Log("場に同じ月のカードが3枚あるため、総取りします！");
            Card hand = clickedHandCard;
            _currentSelectedCard = null;
            hand.SetSelected(false);

            CollectCardsAsync(hand, matchingFieldCards, true).Forget();

            ClearAllHandGlows();
            ClearAllFieldGlows();
        }
        // パターンA：取れるカードが「1枚だけ」の場合 → 自動でそのカードを取る
        else if (matchingFieldCards.Count == 1)
        {
            Card hand = clickedHandCard;
            Card field = matchingFieldCards[0];

            hand.SetSelected(false);
            _currentSelectedCard = null;

            CollectCardsAsync(hand, new List<Card> { field }, true).Forget();

            ClearAllHandGlows();
            ClearAllFieldGlows();
        }
        // パターンB：取れるカードが「2枚」の場合 → 場札の該当カードを光らせて、どちらを取るかクリックを待つ
        else if (matchingFieldCards.Count == 2)
        {
            Debug.Log($"取れるカードが {matchingFieldCards.Count} 枚あります。場札を選択してください。");
            HighlightMatchingFieldCards(clickedHandCard.Data.month);
        }
        // パターンC：取れるカードが「ない」場合 → そのまま場札として出す
        else
        {
            Debug.Log("取れるカードがないため、場札として出します。");
            Card hand = clickedHandCard;
            _currentSelectedCard = null;
            hand.SetSelected(false);

            // 場へ移動する間、残りの手札や場札の下を通らないようにする
            hand.SetOnTop(true);
            if (fieldView != null) fieldView.AddCard(hand, true);
            LandOnFieldAsync(hand).Forget();

            // 親が変わったので、安全に再整列
            playerHandView.Rearrange(hand);

            hand.SetGlow(false);
            ClearAllHandGlows();

            DrawFromDeckRoutineAsync(true).Forget();
        }
    }

    /// <summary>
    /// 指定された月の場札をリストアップするヘルパー
    /// </summary>
    private List<Card> GetMatchingFieldCards(int month)
    {
        if (fieldView == null) return new List<Card>();
        return fieldView.Cards.Where(c => c.Data.month == month).ToList();
    }

    /// <summary>
    /// 指定された月の場札だけを光らせるヘルパー
    /// </summary>
    private void HighlightMatchingFieldCards(int month)
    {
        if (fieldView == null) return;
        foreach (Card fc in fieldView.Cards)
        {
            fc.SetGlow(fc.Data.month == month);
        }
    }

    /// <summary>
    /// すべての場札の光を消すヘルパー
    /// </summary>
    private void ClearAllFieldGlows()
    {
        if (fieldView == null) return;
        foreach (Card fc in fieldView.Cards)
        {
            fc.SetGlow(false);
        }
    }

    private async UniTaskVoid DrawFromDeckRoutineAsync(bool isPlayer)
    {
        // 開始時点の局のトークンを保持する（途中で局が終わったら、この処理ごと止まる）
        CancellationToken ct = _roundToken;

        _currentState = TurnState.CheckingMatch;

        await UniTask.Delay(TimeSpan.FromSeconds(deckDrawAnticipationDelay), cancellationToken: ct);

        if (deckController == null || deckController.Count == 0)
        {
            Debug.LogWarning("山札が空になりました。");
            if (IsHandsEmpty())
            {
                EndRound(isDraw: true, isPlayerWinner: false, points: 0);
                return;
            }
            SetNextTurn(isPlayer);
            return;
        }

        Card drawnCard = deckController.DrawCard();

        // 🌟 めくった札は、場に落ち着くまで場札より手前に描画する
        drawnCard.SetOnTop(true);

        // 🌟 山札の場所でくるっとめくって表向きにする。まだ場には加えない（一致判定＆選択が確定するまで待機させる）
        SoundSystem.Play(Sfx.CardFlip);
        await drawnCard.FlipAsync(true, deckFlipDuration, ct);

        Debug.Log($"山札からめくった札: {drawnCard.Data.month}月 ({drawnCard.Data.type})");

        // 山札から引いたカードと一致する場札を全て取得
        List<Card> matchingFieldCards = fieldView != null
            ? fieldView.Cards.Where(c => c.Data.month == drawnCard.Data.month).ToList()
            : new List<Card>();

        // 山札の場所でめくり演出を見せるための待機
        await UniTask.Delay(TimeSpan.FromSeconds(deckCardRevealDelay), cancellationToken: ct);

        if (matchingFieldCards.Count > 0)
        {
            // 🌟 山札からめくった時も、場に3枚あれば総取り（合計4枚獲得）になる
            if (matchingFieldCards.Count == 3)
            {
                Debug.Log($"【山札めくり3枚一致】{drawnCard.Data.month}月が場札の3枚すべてと一致！総取りします。");
            }
            else if (matchingFieldCards.Count == 2 && isPlayer)
            {
                // 🌟 プレイヤーの番で2枚一致した場合は、自動選択せず場札を光らせてクリックでの選択を待つ
                Debug.Log($"【山札めくり複数一致】取れるカードが{matchingFieldCards.Count}枚あります。場札を選択してください。");

                _pendingDeckMatchCandidates = matchingFieldCards;
                _selectedDeckMatchFieldCard = null;
                _currentState = TurnState.SelectingDeckMatch;
                HighlightMatchingFieldCards(drawnCard.Data.month);

                await UniTask.WaitUntil(() => _selectedDeckMatchFieldCard != null, cancellationToken: ct);

                matchingFieldCards = new List<Card> { _selectedDeckMatchFieldCard };

                ClearAllFieldGlows();
                _pendingDeckMatchCandidates = null;
                _selectedDeckMatchFieldCard = null;
                _currentState = TurnState.CheckingMatch;
            }
            else if (matchingFieldCards.Count == 2)
            {
                // NPCの番で2枚一致した場合は、敵AIがどちらを取るか選ぶ
                CardData chosen = _npcBrain.ChooseDeckMatch(
                    BuildEnemySnapshot(), drawnCard.Data, matchingFieldCards.Select(c => c.Data).ToList());
                Card chosenCard = matchingFieldCards.FirstOrDefault(c => c.Data == chosen) ?? matchingFieldCards[0];
                Debug.Log($"【山札めくり一致】{drawnCard.Data.month}月が場札と一致！NPCが {chosenCard.Data.id} を獲得します。");
                matchingFieldCards = new List<Card> { chosenCard };
            }
            else
            {
                Debug.Log($"【山札めくり一致】{drawnCard.Data.month}月が場札と一致！獲得します。");
                matchingFieldCards = new List<Card> { matchingFieldCards[0] };
            }

            // 🌟 CollectCardsAsync が自前で場への追従・重ね合わせ移動を行うため、
            //     ここで AddCard（Rearrangeによるグリッド移動）は呼ばない（二重アニメーションによるちらつき防止）
            await CollectCardsAsync(drawnCard, matchingFieldCards, isPlayer, shouldTriggerNextStep: false);
        }
        else
        {
            Debug.Log($"【山札めくり不一致】一致する月がないため、場札に加えます。");
            if (fieldView != null) fieldView.AddCard(drawnCard, true);
            LandOnFieldAsync(drawnCard).Forget();
        }

        if (fieldView != null)
        {
            // 場に出した札・めくった札は、ここで通常の場札と同じ描画順に戻す
            foreach (Card fc in fieldView.Cards) fc.SetOnTop(false);
            fieldView.Rearrange();
        }
        await UniTask.Delay(TimeSpan.FromSeconds(fieldRearrangeDelay), cancellationToken: ct);

        bool isYakuFlowDone = false;
        CheckYakuAndProceed(isPlayer, () =>
        {
            isYakuFlowDone = true;
        });

        // 上がりで局が終わった場合は isYakuFlowDone が立たないが、局のトークンが取り消されてここで止まる
        await UniTask.WaitUntil(() => isYakuFlowDone, cancellationToken: ct);

        if (IsHandsEmpty())
        {
            EndRound(isDraw: true, isPlayerWinner: false, points: 0);
            return;
        }

        SetNextTurn(isPlayer);
    }

    /// <summary>
    /// プレイヤー・敵の両方の手札が尽きたか（=山札切れによる引き分け条件）を判定する
    /// </summary>
    private bool IsHandsEmpty()
    {
        bool playerEmpty = playerHandView == null || !playerHandView.Cards.Any();
        bool enemyEmpty = enemyHandView == null || !enemyHandView.Cards.Any();
        return playerEmpty && enemyEmpty;
    }

    void SetNextTurn(bool currentIsPlayer)
    {
        if (currentIsPlayer)
        {
            _currentState = TurnState.NPCTurn;
            ClearAllHandGlows();

            NPCTurnRoutineAsync().Forget();
        }
        else
        {
            _currentState = TurnState.PlayerTurn;
            Debug.Log("あなたのターンです。");
            HighlightMatchableCards();
        }
    }

    /// <summary>
    /// 手札1枚と、それに一致する場札1枚以上（1枚ペア、または3枚総取り）を獲得エリアへ移す共通処理
    /// </summary>
    private async UniTask CollectCardsAsync(Card handCard, List<Card> fieldCards, bool isPlayer, bool shouldTriggerNextStep = true)
    {
        CancellationToken ct = _roundToken;

        // 獲得処理が始まった瞬間に入力を締め切る（演出中に別の手札を出せてしまうのを防ぐ）
        _currentState = TurnState.CheckingMatch;

        if (handCard != null && fieldCards != null && fieldCards.Count > 0)
        {
            Card overlapTargetCard = fieldCards[0];

            // UIレイアウト破綻対策：親を付け替える前の純粋なワールド座標を一度保持
            Vector3 originalWorldPos = handCard.transform.position;

            // 1. 場札のビューへと親の所属を変更
            handCard.transform.SetParent(fieldView.transform, worldPositionStays: true);
            handCard.transform.position = originalWorldPos;

            // ✨ 親の離脱が確定した瞬間に手札側を再整列
            if (isPlayer && playerHandView != null) playerHandView.Rearrange(handCard);
            else if (!isPlayer && enemyHandView != null) enemyHandView.Rearrange(handCard);

            handCard.SetSelected(false);
            handCard.SetGlow(false);
            handCard.SetFaceUp(true);

            // 🌟 出した札は、重ね演出の間ずっと場札より手前に描画する
            handCard.SetOnTop(true);

            // 2. 移動先のローカル座標を算出（重ね合わせ効果。演出として先頭のカードに重ねる）
            Vector3 fieldLocalPos = overlapTargetCard.transform.localPosition;
            Vector3 overlapTargetPos = fieldLocalPos + captureOverlapOffset;

            handCard.transform.localRotation = overlapTargetCard.transform.localRotation;

            // 3. 補間アニメーション
            handCard.MoveToLocalPositionAsync(overlapTargetPos, captureOverlapDuration, handCard.GetCancellationTokenOnDestroy()).Forget();

            await UniTask.Delay(TimeSpan.FromSeconds(captureOverlapDuration + captureOverlapBuffer), cancellationToken: ct);
            SoundSystem.Play(Sfx.CardPlay);

            // 🌟 札を打ちつけた衝撃。光札が絡むときは強めにして、カメラも揺らす
            bool hasHikari = IsHikari(handCard) || fieldCards.Any(IsHikari);
            float impact = hasHikari ? 1.8f : 1f;
            handCard.PlayImpact(impact);
            foreach (Card fc in fieldCards) fc.PlayImpact(impact * 0.6f);
            if (hasHikari) ShakeCameraAsync(hikariShakeDuration, hikariShakeStrength).Forget();
        }

        CapturedAreaView targetCapturedView = isPlayer ? playerCapturedView : enemyCapturedView;

        SoundSystem.Play(Sfx.CardCapture);
        MoveToCapturedArea(handCard, isPlayer);
        if (fieldCards != null)
        {
            foreach (Card fc in fieldCards)
            {
                MoveToCapturedArea(fc, isPlayer);
            }
        }

        float duration = (targetCapturedView != null) ? targetCapturedView.MoveDuration : captureAreaMoveFallbackDuration;
        await UniTask.Delay(TimeSpan.FromSeconds(duration), cancellationToken: ct);

        if (shouldTriggerNextStep)
        {
            DrawFromDeckRoutineAsync(isPlayer).Forget();
        }
    }

    private static bool IsHikari(Card card)
    {
        return card != null && card.Data != null && string.Equals(card.Data.type, "hikari", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 場へ飛ばした札が着地したときに、音と「パチッ」の弾みを出す
    /// </summary>
    private async UniTaskVoid LandOnFieldAsync(Card card)
    {
        float flight = fieldView != null ? fieldView.MoveDuration : 0f;
        await UniTask.Delay(TimeSpan.FromSeconds(flight), cancellationToken: _roundToken);
        if (card == null) return;

        SoundSystem.Play(Sfx.CardPlay);
        card.PlayImpact();
    }

    private bool _isShakingCamera;

    /// <summary>
    /// カメラを短く揺らす。終わったら（途中で止まっても）必ず元の位置に戻す
    /// </summary>
    private async UniTaskVoid ShakeCameraAsync(float duration, float strength)
    {
        Camera cam = Camera.main;
        if (cam == null || _isShakingCamera) return;

        _isShakingCamera = true;
        Transform camTransform = cam.transform;
        Vector3 origin = camTransform.localPosition;
        try
        {
            float elapsed = 0f;
            while (elapsed < duration)
            {
                float falloff = 1f - elapsed / duration;
                Vector2 offset = UnityEngine.Random.insideUnitCircle * strength * falloff;
                camTransform.localPosition = origin + new Vector3(offset.x, offset.y, 0f);
                await UniTask.Yield(PlayerLoopTiming.Update, _destroyToken);
                elapsed += Time.deltaTime;
            }
        }
        finally
        {
            if (camTransform != null) camTransform.localPosition = origin;
            _isShakingCamera = false;
        }
    }

    void MoveToCapturedArea(Card card, bool isPlayer)
    {
        if (card == null) return;

        card.SetSelected(false);
        card.SetFaceUp(true);
        card.SetGlow(false);
        card.SetOnTop(false); // 獲得エリアに移るので、出した札の一時的な描画順を解除する

        if (isPlayer)
        {
            if (playerCapturedView != null) playerCapturedView.AddCard(card, card.Data.type);
        }
        else
        {
            if (enemyCapturedView != null) enemyCapturedView.AddCard(card, card.Data.type);
        }
    }

    private void CheckYakuAndProceed(bool isPlayer, System.Action onComplete)
    {
        List<YakuResult> activeYakus = CheckAllYaku(isPlayer);
        int currentTotalPoints = activeYakus.Sum(y => y.Points);
        int lastTotalPoints = isPlayer ? _playerLastTotalPoints : _enemyLastTotalPoints;

        if (activeYakus.Count > 0 && currentTotalPoints > lastTotalPoints)
        {
            PlayYakuAnimationAndProceedAsync(isPlayer, activeYakus, currentTotalPoints, onComplete).Forget();
        }
        else
        {
            onComplete?.Invoke();
        }
    }

    /// <summary>
    /// 🌟 役成立時のアニメーション待機と、その後のこいこい判定・ゲーム終了フロー
    /// </summary>
    private async UniTaskVoid PlayYakuAnimationAndProceedAsync(bool isPlayer, List<YakuResult> activeYakus, int currentTotalPoints, System.Action onComplete)
    {
        SoundSystem.Play(Sfx.CutIn);
        if (cutInPresenter != null)
        {
            await cutInPresenter.PlayVictoryAsync(isPlayer, activeYakus, _destroyToken);
        }

        if (yakuWindowManager != null)
        {
            var tcs = new UniTaskCompletionSource();
            yakuWindowManager.ShowYakuList(activeYakus, () => tcs.TrySetResult());
            await tcs.Task;
        }

        if (isPlayer && (playerHandView == null || !playerHandView.Cards.Any()))
        {
            // プレイヤーの最終ターン（手札0枚）で役ができた場合は、次の手番がないのでこいこいは選べず強制的に上がり
            Debug.Log("プレイヤーの最終ターンのため、こいこいできません。強制的に上がりです。");
            OnAgariSelected();
        }
        else if (isPlayer)
        {
            _onFlowCompleteCallback = onComplete;
            OpenKoiKoiWindow(currentTotalPoints);
        }
        else if (enemyHandView != null && enemyHandView.Cards.Any()
                 && _npcBrain.ShouldKoiKoi(BuildEnemySnapshot(), currentTotalPoints))
        {
            audioManager?.PlayEnemyKoiKoiVoice();
            Debug.Log($"NPCがこいこいしました！（現在 {currentTotalPoints}文）");
            _enemyLastTotalPoints = currentTotalPoints;
            _enemyCalledKoiKoi = true;
            UpdateStatusBadges();
            onComplete?.Invoke();
        }
        else
        {
            audioManager?.PlayEnemyAgariVoice();
            Debug.Log("NPCが役を更新しました。勝負あり！");
            OnGameEnd(false);
        }
    }

    private void OpenKoiKoiWindow(int currentTotalPoints)
    {
        _currentState = TurnState.ChoosingKoiKoi;
        if (koiKoiChoicePanel != null)
        {
            koiKoiChoicePanel.SetActive(true);
            _tempCurrentPoints = currentTotalPoints;
        }
        else
        {
            _tempCurrentPoints = currentTotalPoints;
            OnKoiKoiSelected();
        }
    }

    public void OnKoiKoiSelected()
    {
        Debug.Log("こいこい！勝負を続行します。");

        audioManager?.PlayPlayerKoiKoiVoice();
        if (koiKoiChoicePanel != null) koiKoiChoicePanel.SetActive(false);

        _playerLastTotalPoints = _tempCurrentPoints;
        _playerCalledKoiKoi = true;
        UpdateStatusBadges();

        _onFlowCompleteCallback?.Invoke();
        _onFlowCompleteCallback = null;
    }

    public void OnAgariSelected()
    {
        Debug.Log("勝負！ここで上がりです。");
        audioManager?.PlayPlayerAgariVoice();
        if (koiKoiChoicePanel != null) koiKoiChoicePanel.SetActive(false);

        OnGameEnd(true);
    }

    private void OnGameEnd(bool isPlayerWinner)
    {
        SettleAndEndRoundAsync(isPlayerWinner).Forget();
    }

    /// <summary>
    /// 役の合計に倍付け（7文以上・こいこい返し）をかけて精算し、局を終える
    /// </summary>
    private async UniTaskVoid SettleAndEndRoundAsync(bool isPlayerWinner)
    {
        _currentState = TurnState.CheckingMatch;

        List<YakuResult> yakus = CheckAllYaku(isPlayerWinner);
        bool opponentCalledKoiKoi = isPlayerWinner ? _enemyCalledKoiKoi : _playerCalledKoiKoi;
        Settlement settlement = KoiKoiRules.CalculateSettlement(yakus.Sum(y => y.Points), opponentCalledKoiKoi);

        // 倍付けがあるときだけ、内訳を見せる（倍付けなしなら役ウィンドウで表示済み）
        if (settlement.Multiplier > 1)
        {
            List<string> lines = yakus.Select(y => $"{y.Name}  {y.Points}文").ToList();
            lines.AddRange(settlement.Notes);
            await ShowSettlementAsync(lines, settlement.Total);
        }

        EndRound(isDraw: false, isPlayerWinner: isPlayerWinner, points: settlement.Total);
    }

    /// <summary>
    /// 1局の終了処理。累計スコアを更新し、対局が続くなら次局を開始、
    /// 規定局数を消化していればResultシーンへ遷移する
    /// </summary>
    private void EndRound(bool isDraw, bool isPlayerWinner, int points)
    {
        _currentState = TurnState.CheckingMatch;

        SoundSystem.Play(isDraw ? Sfx.RoundDraw : isPlayerWinner ? Sfx.RoundWin : Sfx.RoundLose);

        if (isDraw)
        {
            Debug.Log("🤝【局終了】山札・手札が尽きたため引き分けです。");
        }
        else if (isPlayerWinner)
        {
            GameSession.PlayerScore += points;
            Debug.Log($"✨【局終了】プレイヤーの勝ちです！ 獲得: {points}点 ✨");
        }
        else
        {
            GameSession.EnemyScore += points;
            Debug.Log($"💀【局終了】NPCの勝ちです... 獲得: {points}点 💀");
        }

        UpdateScoreLedger();

        // 上がった側が次の局の親になる（流局なら親はそのまま）
        if (!isDraw) GameSession.PlayerIsDealer = isPlayerWinner;

        GameSession.CurrentRound++;

        if (GameSession.CurrentRound <= GameSession.TotalRounds)
        {
            StartRoundAsync().Forget();
        }
        else
        {
            SceneManager.LoadScene("Result");
        }
    }

    private void UpdateScoreLedger()
    {
        scoreLedger?.UpdateScores(GameSession.PlayerScore, GameSession.EnemyScore);
    }

    private async UniTaskVoid NPCTurnRoutineAsync()
    {
        CancellationToken ct = _roundToken;

        Debug.Log("NPCが考えています...");
        await UniTask.Delay(TimeSpan.FromSeconds(npcThinkDelay), cancellationToken: ct);

        Card npcChoice = null;
        List<Card> fieldChoices = new List<Card>();

        if (fieldView != null && enemyHandView != null)
        {
            // 敵AIが、出す手札と取る場札（3枚なら総取り）を決める。取る札がなければ捨て札になる
            (CardData hand, List<CardData> takes) = _npcBrain.ChooseHandMove(BuildEnemySnapshot());
            npcChoice = enemyHandView.Cards.FirstOrDefault(c => c.Data == hand);
            fieldChoices = fieldView.Cards.Where(c => takes.Contains(c.Data)).ToList();
        }

        if (npcChoice != null && fieldChoices.Count > 0)
        {
            audioManager?.PlayEnemyVoice();
            await CollectCardsAsync(npcChoice, fieldChoices, false);
        }
        else
        {
            if (enemyHandView != null && enemyHandView.transform.childCount > 0)
            {
                audioManager?.PlayEnemyVoice();
                Card discard = npcChoice != null ? npcChoice : enemyHandView.transform.GetChild(0).GetComponent<Card>();
                discard.SetOnTop(true);
                if (fieldView != null) fieldView.AddCard(discard, true);
                LandOnFieldAsync(discard).Forget();

                enemyHandView.Rearrange(discard);

                await UniTask.Delay(TimeSpan.FromSeconds(npcDiscardDelay), cancellationToken: ct);
            }
            DrawFromDeckRoutineAsync(false).Forget();
        }
    }

    /// <summary>
    /// 敵AIに渡す盤面情報を作る（プレイヤーの手札と山札は「見えていない札」としてまとめ、区別しない）
    /// </summary>
    private BoardSnapshot BuildEnemySnapshot()
    {
        var snapshot = new BoardSnapshot();
        if (enemyHandView != null) snapshot.OwnHand.AddRange(enemyHandView.Cards.Select(c => c.Data));
        if (fieldView != null) snapshot.Field.AddRange(fieldView.Cards.Select(c => c.Data));
        if (enemyCapturedView != null) snapshot.OwnCaptured.AddRange(enemyCapturedView.Cards.Select(c => c.Data));
        if (playerCapturedView != null) snapshot.OpponentCaptured.AddRange(playerCapturedView.Cards.Select(c => c.Data));

        if (playerHandView != null)
        {
            List<CardData> playerHand = playerHandView.Cards.Select(c => c.Data).ToList();
            snapshot.OpponentHandCount = playerHand.Count;
            snapshot.OpponentCalledKoiKoi = _playerCalledKoiKoi;
            snapshot.Unknown.AddRange(playerHand);
        }
        if (deckController != null) snapshot.Unknown.AddRange(deckController.RemainingCardData);

        return snapshot;
    }

    private List<YakuResult> CheckAllYaku(bool isPlayer)
    {
        CapturedAreaView targetView = isPlayer ? playerCapturedView : enemyCapturedView;
        List<CardData> capturedCards = targetView != null
            ? targetView.Cards.Select(c => c.Data).ToList()
            : new List<CardData>();

        return YakuEvaluator.CheckAllYaku(capturedCards);
    }

    private void HighlightMatchableCards()
    {
        if (playerHandView == null || fieldView == null) return;

        HashSet<int> fieldMonths = new HashSet<int>(fieldView.Cards.Select(c => c.Data.month));

        foreach (Card handCard in playerHandView.Cards)
        {
            handCard.SetGlow(fieldMonths.Contains(handCard.Data.month));
        }
    }

    private void ClearAllHandGlows()
    {
        if (playerHandView == null) return;

        foreach (Card handCard in playerHandView.Cards)
        {
            handCard.SetGlow(false);
        }
    }
}
