using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 効果音の種類。名前は Resources/Sounds/SE/ の WAV のファイル名と同じにしてある
/// （音は Tools/generate_sounds.py で作り直せる）
/// </summary>
public enum Sfx
{
    CardDeal,
    CardSelect,
    CardPlay,
    CardCapture,
    CardFlip,
    Announce,
    CutIn,
    YakuReveal,
    RoundWin,
    RoundLose,
    RoundDraw,
    UiClick,
}

/// <summary>
/// 効果音と、タイトル・リザルトのBGMを鳴らす常駐プレイヤー。
/// ゲーム起動時に自動で作られ、シーンをまたいで残る（シーンへの配置や Inspector の設定は不要）。
/// 対局中のBGMとボイスは、今まで通り InGameScene の AudioManager が鳴らす
/// </summary>
public class SoundSystem : MonoBehaviour
{
    private const string SePath = "Sounds/SE/";
    private const string BgmPath = "Sounds/BGM/";

    // 音量（AudioManager の BGM 音量 0.1 と揃えてある）
    private const float SeVolume = 0.8f;
    private const float BgmVolume = 0.1f;

    // シーン名 → そのシーンで流すBGM（null なら止める。InGameScene は AudioManager が流す）
    private static readonly Dictionary<string, string> SceneBgm = new Dictionary<string, string>
    {
        { "Title", "TitleBGM" },
        { "Result", "ResultBGM" },
        { "InGameScene", null },
    };

    private static SoundSystem _instance;

    private readonly Dictionary<Sfx, AudioClip> _seClips = new Dictionary<Sfx, AudioClip>();
    private AudioSource _seSource;
    private AudioSource _bgmSource;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Bootstrap()
    {
        if (_instance != null) return;

        var go = new GameObject(nameof(SoundSystem));
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<SoundSystem>();
    }

    /// <summary>効果音を1回鳴らす。ほかの音を止めずに重ねて鳴る</summary>
    public static void Play(Sfx sfx)
    {
        if (_instance == null) return;
        _instance.PlayInternal(sfx);
    }

    private void Awake()
    {
        _seSource = gameObject.AddComponent<AudioSource>();
        _seSource.playOnAwake = false;
        _seSource.spatialBlend = 0f;
        _seSource.volume = SeVolume;

        _bgmSource = gameObject.AddComponent<AudioSource>();
        _bgmSource.playOnAwake = false;
        _bgmSource.spatialBlend = 0f;
        _bgmSource.loop = true;
        _bgmSource.volume = BgmVolume;

        foreach (Sfx sfx in System.Enum.GetValues(typeof(Sfx)))
        {
            AudioClip clip = Resources.Load<AudioClip>(SePath + sfx);
            if (clip != null) _seClips[sfx] = clip;
            else Debug.LogWarning($"SoundSystem: 効果音 {SePath}{sfx} が見つかりません。");
        }

        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (_instance == this) _instance = null;
    }

    private void PlayInternal(Sfx sfx)
    {
        if (_seClips.TryGetValue(sfx, out AudioClip clip))
        {
            _seSource.PlayOneShot(clip);
        }
    }

    private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single) ChangeBgm(scene.name);
        AttachClickSounds(scene);
    }

    private void ChangeBgm(string sceneName)
    {
        SceneBgm.TryGetValue(sceneName, out string bgmName);

        if (string.IsNullOrEmpty(bgmName))
        {
            _bgmSource.Stop();
            _bgmSource.clip = null;
            return;
        }

        AudioClip clip = Resources.Load<AudioClip>(BgmPath + bgmName);
        if (clip == null)
        {
            Debug.LogWarning($"SoundSystem: BGM {BgmPath}{bgmName} が見つかりません。");
            return;
        }

        if (_bgmSource.clip == clip && _bgmSource.isPlaying) return;

        _bgmSource.clip = clip;
        _bgmSource.Play();
    }

    /// <summary>シーンにあるボタン（非表示のものも含む）すべてにクリック音を付ける</summary>
    private void AttachClickSounds(Scene scene)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Button button in root.GetComponentsInChildren<Button>(includeInactive: true))
            {
                button.onClick.AddListener(() => PlayInternal(Sfx.UiClick));
            }
        }
    }
}
