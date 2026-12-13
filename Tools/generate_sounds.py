"""
KoiKoi の効果音(SE)とBGMを合成して WAV で書き出すスクリプト。
標準ライブラリだけで動く。作り直すときは、リポジトリのルートで実行する:

    python Tools/generate_sounds.py

出力先: Assets/Resources/Sounds/SE/*.wav, Assets/Resources/Sounds/BGM/*.wav
（ファイル名は Assets/Scripts/SoundSystem.cs の enum Sfx と合わせてある）
"""

import math
import os
import random
import struct
import wave

SR = 44100
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SE_DIR = os.path.join(ROOT, "Assets", "Resources", "Sounds", "SE")
BGM_DIR = os.path.join(ROOT, "Assets", "Resources", "Sounds", "BGM")

random.seed(20261213)  # 毎回同じ音になるように固定


# ---------------------------------------------------------------- 基本部品

def silence(sec):
    return [0.0] * int(sec * SR)


def mix_into(dst, src, start_sec, gain=1.0, wrap=False):
    """src を dst の start_sec の位置に足し込む。wrap=True ならはみ出た分を先頭へ回す（ループ用）"""
    start = int(start_sec * SR)
    n = len(dst)
    for i, v in enumerate(src):
        j = start + i
        if j >= n:
            if not wrap:
                break
            j %= n
        dst[j] += v * gain


def normalize(samples, peak):
    m = max(1e-9, max(abs(v) for v in samples))
    return [v * peak / m for v in samples]


def fade(samples, fade_in=0.002, fade_out=0.01):
    n = len(samples)
    fi = max(1, int(fade_in * SR))
    fo = max(1, int(fade_out * SR))
    out = list(samples)
    for i in range(min(fi, n)):
        out[i] *= i / fi
    for i in range(min(fo, n)):
        out[n - 1 - i] *= i / fo
    return out


def lowpass(samples, cutoff):
    """一次のローパス。cutoff はHz（固定）"""
    a = 1.0 - math.exp(-2.0 * math.pi * cutoff / SR)
    y = 0.0
    out = []
    for x in samples:
        y += a * (x - y)
        out.append(y)
    return out


def highpass(samples, cutoff):
    lp = lowpass(samples, cutoff)
    return [x - l for x, l in zip(samples, lp)]


def noise(sec):
    return [random.uniform(-1.0, 1.0) for _ in range(int(sec * SR))]


def env_exp(n_samples, tau):
    """指数減衰エンベロープ（tau 秒で 1/e）"""
    return [math.exp(-(i / SR) / tau) for i in range(n_samples)]


def sine(freq, sec, phase=0.0):
    return [math.sin(2 * math.pi * freq * i / SR + phase) for i in range(int(sec * SR))]


def pluck(freq, sec, decay=0.996, brightness=0.5):
    """Karplus-Strong による撥弦音（琴っぽい音）"""
    period = max(2, int(round(SR / freq)))
    buf = lowpass([random.uniform(-1.0, 1.0) for _ in range(period)], 2000 + 8000 * brightness)
    out = []
    idx = 0
    for _ in range(int(sec * SR)):
        v = buf[idx]
        nxt = buf[(idx + 1) % period]
        buf[idx] = decay * 0.5 * (v + nxt)
        out.append(v)
        idx = (idx + 1) % period
    # 撥いた瞬間の「爪の当たり」を少し足す
    attack = [x * math.exp(-i / (SR * 0.004)) * 0.4 for i, x in enumerate(noise(0.02))]
    mix_into(out, highpass(attack, 1500), 0.0)
    return fade(out, 0.0005, 0.05)


def taiko(freq_start=120.0, freq_end=55.0, sec=0.7, tau=0.18):
    """太鼓の「ドン」：音程が下がるサイン波＋皮のノイズ"""
    n = int(sec * SR)
    out = []
    phase = 0.0
    for i in range(n):
        t = i / SR
        f = freq_end + (freq_start - freq_end) * math.exp(-t / 0.05)
        phase += 2 * math.pi * f / SR
        out.append(math.sin(phase) * math.exp(-t / tau))
    skin = lowpass(noise(0.08), 900)
    skin = [x * math.exp(-i / (SR * 0.015)) for i, x in enumerate(skin)]
    mix_into(out, skin, 0.0, 0.6)
    return fade(out, 0.0005, 0.05)


def note_freq(name):
    """'A4' や 'C#5' を周波数にする"""
    names = {"C": 0, "C#": 1, "D": 2, "D#": 3, "E": 4, "F": 5, "F#": 6,
             "G": 7, "G#": 8, "A": 9, "A#": 10, "B": 11}
    pitch, octave = name[:-1], int(name[-1])
    midi = 12 * (octave + 1) + names[pitch]
    return 440.0 * 2 ** ((midi - 69) / 12)


def write_wav(path, samples):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        frames = bytearray()
        for v in samples:
            v = max(-1.0, min(1.0, v))
            frames += struct.pack("<h", int(v * 32767))
        w.writeframes(bytes(frames))
    print(f"  {os.path.relpath(path, ROOT)}  ({len(samples) / SR:.2f}s)")


# ---------------------------------------------------------------- 効果音

def se_card_play():
    """パチッ：札を打ちつける音"""
    n = int(0.12 * SR)
    snap = highpass(noise(0.12), 1200)
    snap = [x * e for x, e in zip(snap, env_exp(n, 0.006))]
    thump = [x * e for x, e in zip(sine(190, 0.12), env_exp(n, 0.025))]
    out = [s + 0.7 * t for s, t in zip(snap, thump)]
    return fade(out, 0.0002, 0.02)


def se_card_select():
    """コツッ：手札を選ぶ小さな音"""
    n = int(0.06 * SR)
    tone = [x * e for x, e in zip(sine(1300, 0.06), env_exp(n, 0.012))]
    click = highpass(noise(0.06), 3000)
    click = [x * e * 0.3 for x, e in zip(click, env_exp(n, 0.003))]
    return fade([a + b for a, b in zip(tone, click)], 0.0002, 0.01)


def se_card_capture():
    """スッ：札をすべらせて取る音"""
    sec = 0.22
    n = int(sec * SR)
    out = lowpass(highpass(noise(sec), 700), 4500)
    for i in range(n):
        t = i / n
        out[i] *= math.sin(math.pi * t) ** 1.5
    return fade(out, 0.002, 0.02)


def se_card_flip():
    """ペラッ：札をめくる音"""
    sec = 0.16
    n = int(sec * SR)
    out = lowpass(highpass(noise(sec), 900), 6000)
    for i in range(n):
        t = i / SR
        flutter = 0.6 + 0.4 * math.sin(2 * math.pi * 45 * t)
        out[i] *= flutter * math.sin(math.pi * i / n)
    mix_into(out, [x * 0.6 for x in se_card_play()], sec * 0.75)
    return fade(out, 0.002, 0.02)


def se_card_deal():
    """シャシャシャッ：札を配る音"""
    out = silence(0.75)
    for k in range(7):
        flick = lowpass(highpass(noise(0.07), 1500), 7000)
        m = len(flick)
        flick = [x * math.sin(math.pi * i / m) ** 2 for i, x in enumerate(flick)]
        mix_into(out, flick, k * 0.085 + random.uniform(-0.01, 0.01), 0.8 + 0.2 * random.random())
    return fade(out, 0.002, 0.03)


def se_announce():
    """ドン：告知の太鼓"""
    return taiko(130, 58, 0.9, 0.22)


def se_cut_in():
    """シュッ：カットインの風切り音（フィルタを開いて閉じる）"""
    sec = 0.7
    n = int(sec * SR)
    src = noise(sec)
    out = []
    y = 0.0
    for i, x in enumerate(src):
        t = i / n
        cutoff = 300 + 7000 * math.sin(math.pi * min(1.0, t * 1.4)) ** 2
        a = 1.0 - math.exp(-2.0 * math.pi * cutoff / SR)
        y += a * (x - y)
        out.append(y * math.sin(math.pi * t) ** 0.8)
    mix_into(out, taiko(160, 70, 0.5, 0.12), 0.35, 0.5)
    return fade(out, 0.005, 0.03)


def se_yaku_reveal():
    """ポロン：役が1つ出るたびの琴"""
    out = silence(1.2)
    mix_into(out, pluck(note_freq("A4"), 1.1, 0.997, 0.6), 0.0)
    mix_into(out, pluck(note_freq("E5"), 1.0, 0.997, 0.6), 0.07)
    return out


def se_round_win():
    """勝ち：陽音階で駆け上がる琴＋太鼓"""
    out = silence(2.6)
    notes = ["D4", "E4", "G4", "A4", "B4", "D5", "E5"]
    for k, nm in enumerate(notes):
        mix_into(out, pluck(note_freq(nm), 1.6, 0.997, 0.7), k * 0.09)
    t_end = len(notes) * 0.09 + 0.05
    for nm in ["D4", "A4", "D5", "G5"]:
        mix_into(out, pluck(note_freq(nm), 2.0, 0.998, 0.6), t_end, 0.9)
    mix_into(out, taiko(), t_end, 0.8)
    return out


def se_round_lose():
    """負け：都節音階でゆっくり下がる琴"""
    out = silence(2.8)
    notes = ["B4", "A4", "F4", "E4"]
    for k, nm in enumerate(notes):
        mix_into(out, pluck(note_freq(nm), 1.8, 0.996, 0.4), k * 0.32)
    mix_into(out, pluck(note_freq("E3"), 1.8, 0.997, 0.3), len(notes) * 0.32, 0.8)
    mix_into(out, taiko(90, 45, 0.9, 0.3), len(notes) * 0.32, 0.6)
    return out


def se_round_draw():
    """引き分け：どっちつかずの2音"""
    out = silence(1.8)
    mix_into(out, pluck(note_freq("E4"), 1.5, 0.997, 0.5), 0.0)
    mix_into(out, pluck(note_freq("A4"), 1.5, 0.997, 0.5), 0.25)
    mix_into(out, pluck(note_freq("E4"), 1.4, 0.997, 0.5), 0.5)
    return out


def se_ui_click():
    """カチッ：ボタンの音（拍子木っぽい木の音）"""
    n = int(0.08 * SR)
    wood = [math.sin(2 * math.pi * 1050 * i / SR) * math.exp(-i / (SR * 0.018)) +
            0.5 * math.sin(2 * math.pi * 2380 * i / SR) * math.exp(-i / (SR * 0.009))
            for i in range(n)]
    click = highpass(noise(0.08), 2500)
    click = [x * e * 0.3 for x, e in zip(click, env_exp(n, 0.002))]
    return fade([a + b for a, b in zip(wood, click)], 0.0002, 0.01)


# ---------------------------------------------------------------- BGM

def make_bgm(scale, bass_notes, bpm, bars, motif_seed, melody_gain, density, taiko_pattern):
    """
    五音音階からメロディを作る、ループできるBGM。
    最後にはみ出た余韻は先頭へ回すので、つなぎ目が切れない。
    """
    rng = random.Random(motif_seed)
    beat = 60.0 / bpm
    total = bars * 4 * beat
    out = silence(total)

    # 2小節のモチーフを作って、少しずつ変えながら繰り返す
    def make_motif():
        steps = []
        idx = rng.randrange(len(scale) // 2, len(scale))
        for eighth in range(16):
            if eighth % 2 == 0 or rng.random() < density:
                idx = max(0, min(len(scale) - 1, idx + rng.choice([-2, -1, -1, 0, 1, 1, 2])))
                steps.append((eighth, scale[idx]))
        return steps

    motif_a = make_motif()
    motif_b = make_motif()
    for bar_pair in range(bars // 2):
        motif = motif_a if bar_pair % 4 in (0, 1) else motif_b
        offset = bar_pair * 8 * beat
        for eighth, nm in motif:
            if bar_pair % 2 == 1 and eighth >= 12:
                continue  # 2回目は終わりを空けて「間」を作る
            t = offset + eighth * beat / 2
            mix_into(out, pluck(note_freq(nm), 1.8, 0.997, 0.55), t, melody_gain, wrap=True)

    # 1小節ごとの低音（琴の低い弦）
    for bar in range(bars):
        nm = bass_notes[bar % len(bass_notes)]
        mix_into(out, pluck(note_freq(nm), 3.0, 0.998, 0.25), bar * 4 * beat, 0.55, wrap=True)
        mix_into(out, pluck(note_freq(nm), 2.0, 0.998, 0.25), (bar * 4 + 2.5) * beat, 0.3, wrap=True)

    # 小さめの太鼓
    for bar in range(bars):
        for b, gain in taiko_pattern:
            mix_into(out, taiko(110, 55, 0.6, 0.15), (bar * 4 + b) * beat, gain, wrap=True)

    return normalize(out, 0.7)


def bgm_title():
    scale = ["E4", "F4", "A4", "B4", "C5", "E5", "F5", "A5"]  # 都節音階
    bass = ["E3", "E3", "A2", "B2"]
    return make_bgm(scale, bass, bpm=84, bars=16, motif_seed=7, melody_gain=0.8,
                    density=0.45, taiko_pattern=[(0, 0.35), (2.5, 0.15)])


def bgm_result():
    scale = ["D4", "E4", "G4", "A4", "B4", "D5", "E5", "G5"]  # 陽音階
    bass = ["G2", "D3", "E3", "D3"]
    return make_bgm(scale, bass, bpm=72, bars=12, motif_seed=21, melody_gain=0.7,
                    density=0.25, taiko_pattern=[(0, 0.25)])


# ---------------------------------------------------------------- main

def main():
    se = {
        "CardDeal": se_card_deal,
        "CardSelect": se_card_select,
        "CardPlay": se_card_play,
        "CardCapture": se_card_capture,
        "CardFlip": se_card_flip,
        "Announce": se_announce,
        "CutIn": se_cut_in,
        "YakuReveal": se_yaku_reveal,
        "RoundWin": se_round_win,
        "RoundLose": se_round_lose,
        "RoundDraw": se_round_draw,
        "UiClick": se_ui_click,
    }
    print("SE:")
    for name, fn in se.items():
        write_wav(os.path.join(SE_DIR, name + ".wav"), normalize(fn(), 0.85))

    print("BGM:")
    write_wav(os.path.join(BGM_DIR, "TitleBGM.wav"), bgm_title())
    write_wav(os.path.join(BGM_DIR, "ResultBGM.wav"), bgm_result())


if __name__ == "__main__":
    main()
