"""Synthesize the promo soundtrack: soft chiptune at 120 BPM plus SFX from events.json.
usage: python music.py events.json out.wav
"""
import json, sys, wave
import numpy as np

SR = 44100
ev = json.load(open(sys.argv[1]))
DUR = ev['dur']
N = int(SR * DUR)
L = np.zeros(N); R = np.zeros(N)
rng = np.random.default_rng(7)
BEAT = 0.5

def hz(m): return 440.0 * 2 ** ((m - 69) / 12)
def env(n, a=0.005, d=0.1, s=0.6, r=0.1, hold=None):
    t = np.arange(n) / SR; hold = hold if hold is not None else n / SR - r
    e = np.where(t < a, t / max(a, 1e-4), s + (1 - s) * np.exp(-(t - a) / max(d, 1e-4)))
    return e * np.clip(1 - (t - hold) / max(r, 1e-4), 0, 1)
def add(sig, t0, gain=1.0, pan=0.0):
    i = int(t0 * SR)
    if i >= N: return
    sig = sig[: N - i]
    L[i:i + len(sig)] += sig * gain * (1 - max(pan, 0))
    R[i:i + len(sig)] += sig * gain * (1 + min(pan, 0))
def osc(kind, f, dur, duty=0.25):
    t = np.arange(int(dur * SR)) / SR; ph = (t * f) % 1
    if kind == 'sq': return np.where(ph < duty, 1.0, -1.0)
    if kind == 'tri': return 4 * np.abs(ph - 0.5) - 1
    if kind == 'saw': return 2 * ph - 1
    return np.sin(2 * np.pi * f * t)
def lp(x, a):  # one-pole lowpass, a in (0,1]
    y = np.empty_like(x); acc = 0.0
    for i in range(len(x)): acc += a * (x[i] - acc); y[i] = acc
    return y
def sweep(f0, f1, dur, kind='sin'):
    n = int(dur * SR); f = np.geomspace(f0, f1, n); ph = np.cumsum(f) / SR
    return np.sin(2 * np.pi * ph) if kind == 'sin' else np.where(ph % 1 < .5, 1.0, -1.0)

# ---------- harmony (F major): Fmaj7 | Dm7 | Bbmaj7 | C6sus
CH = [[53, 57, 60, 64], [50, 53, 57, 60], [46, 50, 53, 57], [48, 53, 55, 60]]
BASS = [41, 38, 34, 36]
bars = int(DUR / 2) + 1
def section(t):
    if t < 4.4: return 'intro'
    if t < 38: return 'main'
    if t < 41: return 'boss'
    if t < 43.4: return 'win'
    return 'outro'

for b in range(bars):
    t0 = b * 2.0
    if t0 >= DUR: break
    c = CH[b % 4]; sec = section(t0 + .01)
    # pad: detuned sines, soft
    for m in c:
        for det in (-0.12, 0.12):
            s = osc('sin', hz(m + 12) * (1 + det / 100), 2.1) + .3 * osc('tri', hz(m + 12) * (1 + det / 100), 2.1)
            add(s * env(len(s), a=.3, d=1, s=.8, r=.4), t0, .022 if sec != 'outro' else .03, det * 3)
    # arp 16ths, pulse wave, filtered
    if sec != 'win':
        pat = [0, 1, 2, 3, 2, 1, 2, 3]
        for k in range(16 if sec != 'intro' else 8):
            step = 2.0 / (16 if sec != 'intro' else 8)
            m = c[pat[k % 8]] + 24 + (12 if k % 8 == 3 else 0)
            s = osc('sq', hz(m), step * .9, duty=.25)
            s = s * env(len(s), a=.002, d=.06, s=.25, r=.03)
            add(s, t0 + k * step, .035 if sec != 'outro' else .03, .35 if k % 2 else -.35)
    if sec in ('main', 'boss', 'win'):
        # bass (triangle) on 8ths with octave bounce
        for k in range(8):
            m = BASS[b % 4] + (12 if k % 2 else 0)
            s = osc('tri', hz(m), .24); add(s * env(len(s), d=.12, s=.5, r=.04), t0 + k * .25, .16)
        for k in range(4):
            bt = t0 + k * BEAT
            # kick
            if k in (0, 2) or sec == 'boss':
                s = sweep(150, 45, .22) * env(int(.22 * SR), a=.001, d=.12, s=0, r=.02); add(s, bt, .42)
            # clap/snare
            if k in (1, 3):
                n = int(.18 * SR); s = rng.uniform(-1, 1, n); s = s - lp(s, .25)
                add(s * env(n, a=.001, d=.05, s=0, r=.02), bt, .11, .1)
            # hats
            hs = 4 if sec == 'boss' else 2
            for h in range(hs):
                n = int(.05 * SR); s = rng.uniform(-1, 1, n); s = s - lp(s, .6)
                add(s * env(n, a=.001, d=.015, s=0, r=.01), bt + h * BEAT / hs, .05 if h % 2 else .07, -.3)

# ---------- lead melody hooks (pentatonic) in main section
MEL = [(72, 0, .5), (74, .5, .5), (77, 1, .75), (74, 1.75, .25), (72, 2, .5), (69, 2.5, .5), (72, 3, 1),
       (77, 4, .5), (79, 4.5, .5), (81, 5, .75), (79, 5.75, .25), (77, 6, .5), (74, 6.5, .5), (77, 7, 1)]
for start in (9.0, 21.0, 32.0):
    for m, o, d in MEL:
        s = osc('sq', hz(m), d * BEAT * .95, duty=.5) * .6 + osc('tri', hz(m), d * BEAT * .95) * .6
        vib = 1  # simple
        add(s * env(len(s), a=.01, d=.15, s=.55, r=.06), start + o * BEAT, .05, .1)

# ---------- SFX
def sfx(kind, t):
    if kind == 'coin':
        for i, m in enumerate((88, 95)):
            s = osc('sq', hz(m), .09 if i == 0 else .28, .5); add(s * env(len(s), d=.08, s=.4, r=.08), t + i * .07, .07)
    elif kind == 'click':
        n = int(.03 * SR); s = osc('sin', 2400, .03) * np.exp(-np.arange(n) / SR * 180); add(s, t, .18)
    elif kind == 'pop':
        s = sweep(300, 900, .09) * env(int(.09 * SR), d=.04, s=.2, r=.03); add(s, t, .14)
    elif kind == 'whoosh':
        n = int(.6 * SR); s = rng.uniform(-1, 1, n); s = lp(s, .08)
        e = np.sin(np.linspace(0, np.pi, n)) ** 2; add(s * e * 3, t - .15, .16, 0)
        s2 = sweep(400, 1600, .3, 'sq') * env(int(.3 * SR), d=.2, s=.2, r=.05); add(s2, t, .025)
    elif kind == 'tick':
        s = osc('sq', hz(84), .05, .5) * env(int(.05 * SR), d=.03, s=0, r=.01); add(s, t, .045)
    elif kind == 'start':
        for i, m in enumerate((72, 76, 79, 84)):
            s = osc('sq', hz(m), .12, .5); add(s * env(len(s), d=.1, s=.4, r=.03), t + i * .06, .07)
    elif kind == 'sparkle':
        for i in range(8):
            m = 96 + [0, 4, 7, 12, 7, 4, 12, 16][i]
            s = osc('sin', hz(m), .25) * env(int(.25 * SR), d=.12, s=0, r=.05); add(s, t + i * .05, .05, (-1) ** i * .5)
    elif kind == 'combo':
        for i, m in enumerate((79, 83, 86, 91)):
            s = osc('sq', hz(m), .1, .25); add(s * env(len(s), d=.08, s=.4, r=.03), t + i * .05, .065)
    elif kind == 'drop':
        s = sweep(900, 180, .25) * env(int(.25 * SR), d=.15, s=.1, r=.05); add(s, t, .14)
    elif kind == 'jump':
        s = sweep(260, 1200, .22, 'sq') * env(int(.22 * SR), d=.15, s=.2, r=.04); add(s, t, .06)
    elif kind == 'blip':
        for i, m in enumerate((84, 88)):
            s = osc('tri', hz(m), .1); add(s * env(len(s), d=.08, s=.2, r=.03), t + i * .08, .12)
    elif kind == 'fanfare':
        seq = [(65, 0, .12), (69, .12, .12), (72, .24, .12), (77, .36, .5), (76, .9, .15), (77, 1.05, .9)]
        for m, o, d in seq:
            for k, w in (('sq', .06), ('tri', .09)):
                s = osc(k, hz(m + 12), d, .5); add(s * env(len(s), a=.005, d=.2, s=.6, r=.08), t + o, w)
        for m in (53, 57, 60, 65):
            s = osc('saw', hz(m + 12), 2.0); s = lp(s, .05); add(s * env(len(s), a=.02, d=.6, s=.5, r=.8), t + .36, .05)

for kind, t in ev['events']:
    sfx(kind, t)

# ---------- master: stereo echo, fades, normalize
def echo(x, delay, fb, mix):
    d = int(delay * SR); y = x.copy()
    for i in range(1, 5):
        if d * i >= len(x): break
        y[d * i:] += x[: -d * i] * (fb ** i) * mix
    return y
L2 = echo(L, .375, .45, .5); R2 = echo(R, .25, .45, .5)
t = np.arange(N) / SR
fade = np.clip(t / .6, 0, 1) * np.clip((DUR - t) / 1.6, 0, 1)
mix = np.stack([L2, R2], 1) * fade[:, None]
mix = np.tanh(mix * 1.4) / np.tanh(1.4)
mix /= np.max(np.abs(mix)) / 0.89
with wave.open(sys.argv[2], 'wb') as w:
    w.setnchannels(2); w.setsampwidth(2); w.setframerate(SR)
    w.writeframes((mix * 32767).astype('<i2').tobytes())
print('wrote', sys.argv[2], f'{DUR}s')
