#!/usr/bin/env python3
"""게임 소리를 전부 코드로 만든다 (numpy 합성 → ffmpeg로 OGG). 남의 녹음 · 샘플 · 음악을 쓰지 않으므로 저작권 문제가 없다.

  python3 -m venv /tmp/v && /tmp/v/bin/pip install numpy
  /tmp/v/bin/python tools/make_sounds.py            # 전부
  /tmp/v/bin/python tools/make_sounds.py body_earth # 하나만

모든 소리는 이음새 없이 반복된다: 잡음은 주파수 영역에서 만들고(그 자체로 주기적), 음은 길이에 맞는 주파수로 맞추고,
한 번 나는 소리와 울림은 끝을 넘으면 처음으로 감아 넣는다.
난수 씨앗을 고정해서 다시 돌려도 같은 소리가 나온다.
"""
import os, subprocess, sys
import zlib
import numpy as np

SR = 44100
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "SolarVoyage/Assets/_Game/Resources/Audio")


# ── 도구 ────────────────────────────────────────────────

class Maker:
    def __init__(self, name, seconds):
        self.name, self.T = name, float(seconds)
        self.n = int(SR * seconds)
        self.t = np.arange(self.n) / SR
        self.f = np.fft.rfftfreq(self.n, 1 / SR)
        self.rng = np.random.default_rng(zlib.crc32(name.encode()))

    def noise(self, shape):
        """shape(f) 모양 스펙트럼의 주기적 잡음, RMS 1."""
        a = shape(np.maximum(self.f, 1e-3)) * (self.f > 0)
        ph = self.rng.uniform(0, 2 * np.pi, len(a))
        mag = self.rng.rayleigh(1.0, len(a))
        x = np.fft.irfft(a * mag * np.exp(1j * ph), self.n)
        return x / (np.sqrt(np.mean(x * x)) + 1e-12)

    def slow(self, hz, lo=0.0, hi=1.0, sharp=1.0):
        """hz보다 느리게 흔들리는 값 lo~hi."""
        x = self.noise(lambda f: 1 / (1 + (f / hz) ** 6))
        x = 0.5 + 0.5 * np.tanh(x * 0.9)
        return lo + (hi - lo) * x ** sharp

    def q(self, hz):
        """한 바퀴에 정수 번 도는 가장 가까운 주파수."""
        return max(1, round(hz * self.T)) / self.T

    def tone(self, hz, phase=None):
        ph = self.rng.uniform(0, 2 * np.pi) if phase is None else phase
        return np.sin(2 * np.pi * self.q(hz) * self.t + ph)

    def filt(self, x, shape):
        return np.fft.irfft(np.fft.rfft(x) * shape(np.maximum(self.f, 1e-3)), self.n)

    def add(self, buf, at, x):
        """at초에 x를 더한다 (끝을 넘으면 처음으로 감는다)."""
        i = int(at * SR) % self.n
        while len(x):
            m = min(len(x), self.n - i)
            buf[i:i + m] += x[:m]
            x, i = x[m:], 0

    def reverb(self, st, seconds, wet, bright=3500.0, pre=0.02):
        """스테레오 울림 (감쇠하는 잡음과 순환 합성곱)."""
        m = min(int(seconds * 1.6 * SR), self.n)
        out = []
        for ch in range(2):
            ir = np.zeros(self.n)
            tt = np.arange(m) / SR
            ir[:m] = self.rng.normal(0, 1, m) * np.exp(-6.9 * tt / seconds) * np.minimum(1, tt / 0.03)
            ir = np.roll(ir, int(pre * SR))
            H = np.fft.rfft(ir) / np.sqrt(1 + (self.f / bright) ** 4) * (self.f > 60)
            H /= np.sqrt(np.sum(ir * ir))
            out.append(st[ch] + wet * np.fft.irfft(np.fft.rfft(st[ch]) * H, self.n))
        return np.array(out)

    def wide(self, fn, spread=0.6):
        """왼쪽 · 오른쪽을 따로 만들어 넓게."""
        mid, l, r = fn(), fn(), fn()
        return np.array([mid * (1 - spread) + l * spread, mid * (1 - spread) + r * spread])

    def save(self, st, rms_db, peak_db=-1.5, quality=7, deep=False):
        st = np.asarray(st)
        if st.ndim == 1:
            st = np.array([st, st])
        # 노트북 스피커에서 안 들리는 아주 낮은 소리는 덜고, 크기는 실제로 들리는 음역(약 150 Hz 위)으로 맞춘다.
        # deep: 쿵 하는 충돌음은 저음이 곧 무게이므로 덜지 않는다.
        cut = 0 if deep else 0.6
        st = np.array([self.filt(c, lambda f: hp(28, 3)(f) * (1 - cut / (1 + (f / 110) ** 4))) for c in st])
        ear = np.array([self.filt(c, hp(150, 2)) for c in st])
        st *= 10 ** ((rms_db - 5) / 20) / np.sqrt(np.mean(ear * ear))
        loud = np.sqrt(np.mean(st * st))
        st *= min(1, 10 ** (-13 / 20) / loud)  # 저음이 대부분인 소리가 너무 커지지 않게
        lim = 10 ** (peak_db / 20)
        knee = lim * 0.6  # 튀는 부분만 부드럽게 누른다
        a = np.abs(st)
        over = a > knee
        st[over] = np.sign(st[over]) * (knee + (lim - knee) * np.tanh((a[over] - knee) / (lim - knee)))
        os.makedirs(OUT, exist_ok=True)
        path = os.path.join(OUT, self.name + ".ogg")
        pcm = (st.T * 32767).astype("<i2").tobytes()
        subprocess.run(["ffmpeg", "-v", "error", "-y", "-f", "s16le", "-ar", str(SR), "-ac", "2", "-i", "-",
                        "-map_metadata", "-1", "-fflags", "+bitexact", "-flags:a", "+bitexact",
                        "-c:a", "libvorbis", "-q:a", str(quality), path], input=pcm, check=True)
        seam = np.max(np.abs(st[:, 0] - st[:, -1]))
        print(f"{self.name:14s} {self.T:6.1f}s  rms {20*np.log10(np.sqrt(np.mean(st*st))):6.1f} dB  peak {np.max(np.abs(st)):.2f}  seam {seam:.3f}  {os.path.getsize(path)/1e6:.2f} MB")


def lp(c, k=2): return lambda f: 1 / (1 + (f / c) ** (2 * k)) ** 0.5
def hp(c, k=2): return lambda f: 1 / (1 + (c / f) ** (2 * k)) ** 0.5
def bp(c, w): return lambda f: np.exp(-0.5 * (np.log2(f / c) / w) ** 2)   # w = 옥타브
def brown(c, k=2): return lambda f: lp(c, k)(f) / np.maximum(f, 20) ** 1.0
def pink(c, k=2): return lambda f: lp(c, k)(f) / np.maximum(f, 20) ** 0.5
def midi(m): return 440.0 * 2 ** ((m - 69) / 12)


def glide(f0, f1, sec, curve=1.0):
    """주파수가 f0 → f1로 미끄러지는 음 (앞뒤 부드럽게)."""
    n = int(sec * SR)
    u = np.linspace(0, 1, n)
    f = f0 * (f1 / f0) ** (u ** curve)
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.sin(np.pi * u) ** 2


def wind(m, centers, width, hz, lo=0.1, sharp=1.5):
    """여러 음역이 따로 부는 바람."""
    out = np.zeros(m.n)
    for c, g in centers:
        out += g * m.noise(bp(c, width)) * m.slow(hz, lo, 1, sharp)
    return out


def pad(m, buf, at, dur, note, gain, harm=9, roll=1.7, attack=5.0, release=7.0):
    """느리게 피어나는 화음 한 음: 살짝 어긋난 세 겹, 배음이 시간에 따라 열렸다 닫힌다."""
    n = int((dur + release) * SR)
    t = np.arange(n) / SR
    env = np.minimum(1, t / attack) ** 1.5 * np.clip((dur + release - t) / release, 0, 1) ** 1.5
    f0 = midi(note)
    for det, pan in ((-0.0021, 0.15), (0.0, 0.5), (0.0024, 0.85)):
        x = np.zeros(n)
        p0 = m.rng.uniform(0, 2 * np.pi)
        drift = 0.6 * np.sin(2 * np.pi * m.rng.uniform(0.05, 0.12) * t + p0)
        for h in range(1, harm + 1):
            if f0 * h > 5000:
                break
            open_ = np.exp(-(h - 1) * (0.55 - 0.3 * env))
            x += np.sin(2 * np.pi * f0 * h * (1 + det) * t + h * drift * 0.5 + m.rng.uniform(0, 6.28)) * open_ / h ** (roll - 1)
        x *= env * gain * (0.85 + 0.15 * np.sin(2 * np.pi * m.rng.uniform(0.04, 0.09) * t + p0))
        m.add(buf[0], at, x * np.cos(pan * np.pi / 2))
        m.add(buf[1], at, x * np.sin(pan * np.pi / 2))


def bell(m, buf, at, note, gain, decay=5.0, pan=0.5, soft=1.0):
    """유리 종 같은 맑은 음."""
    n = int(decay * 1.6 * SR)
    t = np.arange(n) / SR
    f0 = midi(note)
    x = np.zeros(n)
    for r, g, d in ((1, 1, 1), (2.003, .34, .6), (3.01, .13 * soft, .38), (4.17, .07 * soft, .22), (5.43, .035 * soft, .14)):
        x += g * np.sin(2 * np.pi * f0 * r * t) * np.exp(-4.6 * t / (decay * d))
    x *= np.minimum(1, t / 0.012) * gain
    x[-2000:] *= np.linspace(1, 0, 2000)
    m.add(buf[0], at, x * np.cos(pan * np.pi / 2))
    m.add(buf[1], at, x * np.sin(pan * np.pi / 2))


# ── 배경음 ───────────────────────────────────────────────

def music(name, chords, bar, bells, seed_gap):
    m = Maker(name, bar * len(chords))
    pads, high = np.zeros((2, m.n)), np.zeros((2, m.n))
    for i, ch in enumerate(chords):
        at = i * bar
        for j, note in enumerate(ch):
            pad(m, pads, at + j * 0.35, bar, note, (0.30 if j == 0 else 0.17) * (1 - 0.06 * j))
        # 선율: 화음 안의 음을 드문드문, 같은 음을 이어서 쓰지 않는다
        tones = sorted({12 * o + (x % 12) for x in ch[1:] for o in bells})
        tt, last = at + m.rng.uniform(1.5, 4), None
        while tt < at + bar - 1:
            c = [x for x in tones if x != last and (last is None or abs(x - last) <= 9)] or tones
            last = int(m.rng.choice(c))
            pan = m.rng.uniform(0.2, 0.8)
            bell(m, high, tt, last, 0.075 * m.rng.uniform(0.6, 1), 5.5, pan)
            if m.rng.random() < 0.35:
                bell(m, high, tt + seed_gap, last + 12, 0.022, 4.0, 1 - pan)
            tt += m.rng.choice([2, 3, 4, 5, 6]) * seed_gap * 1.5
    air = m.wide(lambda: m.noise(bp(900, 1.3)) * m.slow(0.07, 0.1, 1, 2)) * 0.012
    mix = m.reverb(pads, 5.0, 0.8, 2600) + m.reverb(high, 7.5, 1.5, 4500, 0.05) + air
    m.save(mix, -21, -2, 6)


def music_drift():
    music("music_drift", [
        [38, 50, 57, 60, 64, 65], [34, 46, 53, 57, 60, 62], [41, 48, 55, 57, 60, 64], [36, 48, 52, 55, 62, 67],
        [43, 50, 55, 58, 62, 69], [38, 50, 53, 57, 64, 65], [46, 53, 58, 60, 62, 69], [45, 52, 55, 60, 62, 64],
        [38, 50, 57, 60, 64, 65], [41, 48, 53, 57, 60, 67], [34, 46, 53, 57, 62, 65], [45, 52, 57, 59, 62, 64]], 16, (5, 6), 0.75)


def music_horizon():
    music("music_horizon", [
        [40, 52, 59, 63, 66, 68], [37, 49, 56, 59, 63, 64], [45, 52, 57, 61, 64, 68], [47, 54, 59, 61, 64, 66],
        [44, 51, 56, 59, 63, 66], [37, 49, 56, 59, 61, 64], [42, 54, 57, 61, 64, 68], [47, 54, 57, 59, 64, 66],
        [40, 52, 56, 59, 63, 66], [45, 52, 57, 59, 61, 68]], 18, (5, 6), 0.9)


# ── 우주선 ───────────────────────────────────────────────

def ship_hum():
    m = Maker("ship_hum", 16)
    x = sum(g * m.tone(h) for h, g in ((52, 1), (104, .45), (156.5, .18), (209, .1))) * m.slow(0.3, 0.8, 1)
    st = m.wide(lambda: m.noise(pink(500)) * 0.35 + m.noise(bp(2600, .7)) * 0.035) + x * 0.5
    m.save(st, -24)


def ship_engine():
    m = Maker("ship_engine", 14)
    def one():
        low = m.noise(brown(130)) * m.slow(3, 0.75, 1)
        mid = m.noise(bp(260, .7)) * m.slow(7, 0.5, 1) * 0.35
        hiss = m.noise(bp(1400, .9)) * m.slow(5, 0.6, 1) * 0.07
        return low + mid + hiss
    tones = sum(g * m.tone(h) for h, g in ((41, .8), (61.5, .5), (82, .35), (123, .2)))
    m.save(m.wide(one, 0.5) + tones * 0.45 * m.slow(1.5, 0.8, 1), -19)


def ship_boost():
    m = Maker("ship_boost", 14)
    def one():
        roar = m.noise(pink(750, 1.5)) * m.slow(9, 0.7, 1)
        body = m.noise(brown(110)) * 0.9
        jet = m.noise(bp(2300, .8)) * m.slow(12, 0.6, 1) * 0.2
        return roar + body + jet
    flutter = 1 + 0.12 * m.tone(17) + 0.08 * m.tone(27)
    beam = sum(g * m.tone(h) for h, g in ((98, .6), (147.2, .4), (196.4, .35), (294.6, .2), (393, .12), (589, .06)))
    m.save(m.wide(one, 0.5) * flutter + beam * 0.5 * m.slow(2, 0.8, 1), -16)


# ── 천체 ────────────────────────────────────────────────

def body_sun():
    m = Maker("body_sun", 32)
    def one():
        x = m.noise(brown(95)) * m.slow(0.5, 0.45, 1) * 1.2
        x += m.noise(bp(210, .6)) * m.slow(1.3, 0.1, 1, 2) * 0.5
        x += m.noise(bp(900, 1.0)) * m.slow(2.5, 0, 1, 4) * 0.22
        pops = np.zeros(m.n)  # 튀는 불꽃
        for _ in range(170):
            d = int(m.rng.uniform(0.01, 0.12) * SR)
            m.add(pops, m.rng.uniform(0, m.T), m.rng.normal(0, 1, d) * np.exp(-np.linspace(0, 6, d)) * m.rng.uniform(.1, 1) ** 2)
        return x + m.filt(pops, bp(700, .9)) * 1.4
    core = sum(g * m.tone(h) * m.slow(0.25, 0.2, 1) for h, g in ((36, 1), (54, .8), (72.4, .5), (90.5, .3)))
    m.save(m.reverb(m.wide(one, .6) + core * 0.7, 2.5, .3, 2000), -18)


def body_rocky():
    m = Maker("body_rocky", 30)
    def one():
        x = m.noise(brown(70)) * m.slow(0.15, 0.3, 1)
        x += m.noise(bp(150, .4)) * m.slow(0.25, 0, 1, 3) * 0.5
        r = np.zeros(m.n)  # 땅속에서 울리는 낮은 굉음
        for _ in range(9):
            d = int(m.rng.uniform(1.5, 4) * SR)
            e = np.linspace(0, 1, d)
            m.add(r, m.rng.uniform(0, m.T), m.rng.normal(0, 1, d) * e ** .3 * (1 - e) ** 3 * m.rng.uniform(.4, 1))
        return x + m.filt(r, bp(85, .7)) * 6
    d = sum(g * m.tone(h) * m.slow(0.12, 0.1, 1) for h, g in ((55, .9), (82.6, .6), (110.4, .35), (164.6, .16)))
    m.save(m.reverb(m.wide(one, .6) + d * 0.7, 6, .7, 900), -20)


def body_mercury():
    m = Maker("body_mercury", 30)
    sizzle = m.wide(lambda: m.noise(bp(3200, .8)) * m.slow(1.2, 0, 1, 3) * 0.13 + m.noise(brown(80)) * .6)
    buf = np.zeros((2, m.n))
    for _ in range(16):  # 금속처럼 식고 달궈지는 소리
        f = m.rng.choice([311, 415, 466, 622, 830]) * m.rng.uniform(.99, 1.01)
        d = m.rng.uniform(1.5, 4)
        tt = np.arange(int(d * SR)) / SR
        x = sum(g * np.sin(2 * np.pi * f * r * tt) for r, g in ((1, 1), (1.506, .5), (2.31, .3))) * np.sin(np.pi * tt / d) ** 2
        p = m.rng.uniform(.1, .9)
        at = m.rng.uniform(0, m.T)
        m.add(buf[0], at, x * (1 - p) * .12); m.add(buf[1], at, x * p * .12)
    d = sum(g * m.tone(h) * m.slow(0.2, 0.2, 1) for h, g in ((77.8, .8), (116.5, .4), (155.6, .3)))
    m.save(m.reverb(sizzle + buf + d * .5, 5, .9, 3500), -21)


def body_venus():
    m = Maker("body_venus", 32)
    def one():
        x = m.noise(brown(160)) * m.slow(0.2, 0.5, 1) * 1.3 + wind(m, ((190, .8), (340, .5), (620, .16)), .35, .35)
        r = np.zeros(m.n)  # 두꺼운 구름 속 천둥
        for _ in range(7):
            d = int(m.rng.uniform(2.5, 5) * SR)
            e = np.linspace(0, 1, d)
            m.add(r, m.rng.uniform(0, m.T), m.rng.normal(0, 1, d) * np.minimum(1, e * 25) * np.exp(-4 * e) * (1 - e) * m.rng.uniform(.4, 1))
        return x + m.filt(r, pink(260)) * 22
    m.save(m.reverb(m.wide(one, .55), 4, .5, 900), -18)


def body_earth():
    m = Maker("body_earth", 36)
    def one():  # 바다 · 바람
        return m.noise(pink(700, 1.5)) * m.slow(0.14, 0.15, 1, 1.4) * .9 + wind(m, ((420, .4), (800, .22)), .4, .25)
    buf = np.zeros((2, m.n))
    for _ in range(70):  # 자기권의 '새벽 합창': 위로 휘는 짧은 휘파람
        f = m.rng.uniform(700, 1700)
        x = glide(f, f * m.rng.uniform(1.25, 1.9), m.rng.uniform(.12, .4), 1.6) * m.rng.uniform(.02, .09)
        p, at = m.rng.uniform(.1, .9), m.rng.uniform(0, m.T)
        m.add(buf[0], at, x * (1 - p)); m.add(buf[1], at, x * p)
    for _ in range(6):   # 번개가 만드는 길게 내려가는 휘파람
        x = glide(m.rng.uniform(3000, 4200), m.rng.uniform(420, 700), m.rng.uniform(1.6, 2.8), .5) * .035
        p, at = m.rng.uniform(.2, .8), m.rng.uniform(0, m.T)
        m.add(buf[0], at, x * (1 - p)); m.add(buf[1], at, x * p)
    d = sum(g * m.tone(h) * m.slow(0.1, 0.2, 1) for h, g in ((65.4, .7), (98, .5), (130.8, .4), (196, .2), (246.9, .1)))
    m.save(m.reverb(m.wide(one, .65) * .55 + buf * 2.2 + d * .33, 4.5, .9, 4000), -21)


def body_mars():
    m = Maker("body_mars", 32)
    def one():
        return (wind(m, ((310, .8), (560, .8), (980, .5), (1700, .2)), .22, .3, .02, 2.2)
                + m.noise(pink(420)) * m.slow(.2, .2, 1) * .55 + m.noise(bp(4200, .6)) * m.slow(.6, 0, 1, 4) * .1)
    m.save(m.reverb(m.wide(one, .7), 2.5, .4, 2500), -21)


def body_jupiter():
    m = Maker("body_jupiter", 36)
    def one():
        x = m.noise(brown(120)) * m.slow(.18, .4, 1) * 1.4 + wind(m, ((130, .9), (230, .6), (430, .25)), .3, .22, .05, 2)
        b = np.zeros(m.n)  # 전파 폭풍: 파도처럼 몰려오는 거친 소리
        for _ in range(14):
            d = int(m.rng.uniform(.8, 2.4) * SR)
            m.add(b, m.rng.uniform(0, m.T), m.rng.normal(0, 1, d) * np.sin(np.pi * np.linspace(0, 1, d)) ** 3 * m.rng.uniform(.3, 1))
        return x + m.filt(b, bp(1100, .8)) * .5
    d = sum(g * m.tone(h) * m.slow(0.12, 0.2, 1) for h, g in ((41.2, 1), (61.7, .6), (82.4, .4), (123.5, .2)))
    m.save(m.reverb(m.wide(one, .6) + d * .6, 6, .6, 1600), -18)


def body_saturn():
    m = Maker("body_saturn", 40)
    buf = np.zeros((2, m.n))
    for _ in range(34):  # 오로라 전파처럼 오르내리는 음
        f = m.rng.choice([220, 261.6, 329.6, 392, 493.9, 587.3])
        x = glide(f, f * m.rng.choice([.67, .75, .84, 1.19, 1.33, 1.5]), m.rng.uniform(3, 8)) * m.rng.uniform(.04, .12)
        p, at = m.rng.uniform(.05, .95), m.rng.uniform(0, m.T)
        m.add(buf[0], at, x * (1 - p)); m.add(buf[1], at, x * p)
    for _ in range(90):  # 고리 알갱이가 반짝이는 소리
        bell(m, buf, m.rng.uniform(0, m.T), m.rng.choice([88, 91, 93, 95, 98, 100]), m.rng.uniform(.002, .011), .8, m.rng.uniform(0, 1), .6)
    base = m.wide(lambda: m.noise(brown(110)) * m.slow(.15, .4, 1) + wind(m, ((260, .4),), .4, .2)) * .35
    d = sum(g * m.tone(h) * m.slow(0.1, 0.2, 1) for h, g in ((55, .8), (82.4, .5), (110, .3)))
    m.save(m.reverb(buf * 1.6 + base + d * .22, 8, 1.2, 4200), -21)


def ice_giant(name, tones, winds, speed):
    m = Maker(name, 36)
    glass = np.zeros((2, m.n))
    for h, g in tones:
        for ch in range(2):
            glass[ch] += g * m.tone(h * m.rng.uniform(.9985, 1.0015)) * m.slow(speed, 0, 1, 2.2)
    st = m.wide(lambda: wind(m, winds, .25, speed * 2, .05, 2) + m.noise(brown(90)) * .7) * .6 + glass * .42
    m.save(m.reverb(st, 7, 1.0, 2800), -20.5)


def body_uranus():
    ice_giant("body_uranus", ((69.3, .9), (138.6, .6), (207.7, .5), (277.2, .4), (369.9, .3), (554.4, .15)), ((350, .6), (700, .3)), .12)


def body_neptune():
    ice_giant("body_neptune", ((49, 1), (73.4, .7), (98, .5), (146.8, .4), (220, .25), (329.6, .12)), ((170, .9), (290, .7), (520, .4), (1100, .12)), .22)


def body_ice():
    m = Maker("body_ice", 34)
    buf = np.zeros((2, m.n))
    for _ in range(26):
        bell(m, buf, m.rng.uniform(0, m.T), m.rng.choice([64, 67, 69, 71, 74, 76, 79, 83]), m.rng.uniform(.02, .07), 4, m.rng.uniform(.1, .9), .8)
    for _ in range(12):  # 얼음이 갈라지며 휘는 소리
        f = m.rng.uniform(500, 1400)
        x = glide(f, f * m.rng.uniform(.35, .6), m.rng.uniform(.15, .5), .4) * m.rng.uniform(.03, .09)
        p, at = m.rng.uniform(.1, .9), m.rng.uniform(0, m.T)
        m.add(buf[0], at, x * (1 - p)); m.add(buf[1], at, x * p)
    d = sum(g * m.tone(h) * m.slow(0.1, 0.1, 1) for h, g in ((82.4, .8), (123.5, .5), (164.8, .4), (247, .25)))
    base = m.wide(lambda: m.noise(brown(100)) * .5 + m.noise(bp(1900, .5)) * m.slow(.3, 0, 1, 3) * .07)
    m.save(m.reverb(buf * 1.5 + d * .2 + base * .4, 8, 1.2, 4800), -22)


def body_comet():
    m = Maker("body_comet", 30)
    def one():  # 얼음이 김으로 뿜어져 나오는 소리
        return (m.noise(bp(2600, .9)) * m.slow(.7, .25, 1, 1.6) * .5 + m.noise(bp(6000, .6)) * m.slow(1.5, 0, 1, 3) * .14
                + m.noise(pink(380)) * m.slow(.3, .4, 1) * .7)
    d = sum(g * m.tone(h) * m.slow(0.2, 0.1, 1) for h, g in ((146.8, .6), (220.3, .5), (330, .3), (440.6, .15)))
    m.save(m.reverb(m.wide(one, .7) + d * .25, 4, .6, 5000), -23)


# ── 공격 (한 번 나는 소리는 끝에서 소리가 0이라 감기지 않는다) ─────────

def thud(t, at, low, drop, hold, power):
    """쿵 하나: 높은 데서 빠르게 낮아지는 두꺼운 저음. 처음을 둥글게 열어 '탁' 하는 소리가 없다.
    배음을 일그러뜨려 넣어서 저음이 약한 스피커에서도 묵직하게 들린다."""
    u = np.maximum(t - at, 0)
    f = low * (1 + drop * np.exp(-u * 9))
    env = (1 - np.exp(-u / .012)) ** 2 * np.exp(-u / hold)
    x = np.sin(2 * np.pi * np.cumsum(f * (t >= at)) / SR) * env
    return (np.tanh(x * 3.2 + .5 * env) * .6 - np.tanh(.5 * env) * .6 + x * .5) * power


def quake(m, sec, low, beats, body):
    """쿠 · 쿠 · 쿵 + 땅이 울리는 긴 여운. beats = (때, 세기, 길이)."""
    t = m.t
    main = beats[-1][0]
    kung = sum(thud(t, at, low * (1.25 if at < main else 1), 1.6, hold, g) for at, g, hold in beats)
    # 쿵마다 흙과 바위가 같이 밀리는 낮은 잡음
    push = sum((1 - np.exp(-np.maximum(t - at, 0) / .018)) ** 2 * np.exp(-np.maximum(t - at, 0) / (hold * .8)) * g for at, g, hold in beats)
    roll = (1 - np.exp(-np.maximum(t - main, 0) / .15)) * np.exp(-np.maximum(t - main, 0) * 3.4 / sec)
    def one():
        return (m.noise(brown(210, 3)) * push * .55 + m.noise(bp(120, .8)) * push * .35
                + m.noise(brown(130, 3)) * roll * m.slow(7, .25, 1, 1.4) * body + m.noise(bp(230, .7)) * roll * m.slow(9, 0, 1, 3) * body * .35)
    st = m.wide(one, .55) + kung
    return np.array([m.filt(c, lp(900, 2)) for c in st])


def hit(name, sec, low, beats, body, level):
    m = Maker(name, sec)
    tail = np.clip((sec - m.t) / (sec * .35), 0, 1) ** 1.5
    m.save(quake(m, sec, low, beats, body) * tail, level, -1, deep=True)


def attack_hit_small(): hit("attack_hit_small", 5, 56, ((0, .8, .045), (.15, .95, .055), (.33, 1.4, .45)), .3, -17)
def attack_hit_mid(): hit("attack_hit_mid", 9, 50, ((0, .85, .055), (.18, 1.0, .07), (.40, 1.6, .75)), .45, -16)
def attack_hit_big(): hit("attack_hit_big", 15, 44, ((0, .95, .07), (.22, 1.1, .085), (.48, 1.8, 1.2)), .6, -15)


def attack_nova():
    m = Maker("attack_nova", 20)
    t = m.t
    tail = np.clip((20 - t) / 8, 0, 1) ** 1.5
    def one():
        return m.noise(bp(500, 1.2)) * np.exp(-t * .5) * (1 - np.exp(-t / .5)) * .3  # 퍼져 나가는 껍질
    shine = sum(np.sin(2 * np.pi * h * t + i) * np.exp(-t * (.25 + i * .06)) * .05 for i, h in enumerate((110, 164.8, 220, 329.6))) * (1 - np.exp(-t / .6))
    q = quake(m, 20, 40, ((0, 1.0, .08), (.25, 1.15, .1), (.54, 1.9, 2.0)), .7)
    m.save((q + m.wide(one, .7) + shine) * tail, -15, -1, deep=True)


def attack_launch():
    m = Maker("attack_launch", 4)
    t = m.t
    env = np.minimum(t / .03, 1) * np.exp(-t * .9) * np.clip((4 - t) / 1.5, 0, 1)
    def one(): return m.noise(bp(420, 1.4)) * env + m.noise(hp(2000)) * env * np.exp(-t * 1.5) * .35
    thump = np.sin(2 * np.pi * np.cumsum(70 * (1 + np.exp(-t * 14))) / SR) * np.exp(-t * 7)
    m.save(m.wide(one, .5) + thump * 1.2, -19, -1.5)


def attack_summon():
    m = Maker("attack_summon", 5)
    t = m.t
    env = np.sin(np.pi * np.clip(t / 5, 0, 1)) ** 1.5
    tones = sum(np.sin(2 * np.pi * h * t * (1 - .02 * t / 5) + i * 1.3) * g for i, (h, g) in enumerate(((55, .8), (82.4, .5), (110.6, .4), (165, .2), (233, .12))))
    def one(): return m.noise(bp(300, 1.1)) * .5 * m.slow(3, .4, 1)
    m.save((m.wide(one, .7) + tones) * env, -21, -2)


def attack_laser():
    m = Maker("attack_laser", 4)
    buzz = sum(m.tone(110 * k) / k ** .8 for k in (1, 2, 3, 4, 6, 8)) * .35 + m.tone(1320) * .06 + m.tone(1327) * .06
    def one(): return m.noise(bp(3200, .7)) * m.slow(14, .3, 1) * .35 + m.noise(bp(500, .8)) * .25
    m.save(m.wide(one, .5) + buzz * m.slow(11, .75, 1), -20)


def attack_rumble():
    m = Maker("attack_rumble", 16)
    def one(): return m.noise(brown(120)) * m.slow(2, .4, 1) + m.noise(bp(240, .8)) * m.slow(5, 0, 1, 3) * .4 + m.noise(bp(900, .9)) * m.slow(8, 0, 1, 6) * .25
    m.save(m.wide(one, .65), -18)


ALL = [attack_hit_small, attack_hit_mid, attack_hit_big, attack_nova, attack_launch, attack_summon, attack_laser, attack_rumble, music_drift, music_horizon, ship_hum, ship_engine, ship_boost, body_sun, body_mercury, body_venus, body_earth, body_mars,
       body_jupiter, body_saturn, body_uranus, body_neptune, body_rocky, body_ice, body_comet]

if __name__ == "__main__":
    want = set(sys.argv[1:])
    for fn in ALL:
        if not want or fn.__name__ in want:
            fn()
