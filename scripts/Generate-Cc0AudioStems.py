#!/usr/bin/env python3
"""
Deterministic generator for MatrixCalmonical's 5 bundled CC0 1.0 Universal stereo audio stems.
All compositions, rhythms, harmonies, and DSP timbres are 100% original mathematical synthesis
dedicated to the public domain under CC0 1.0 Universal (zero samples, zero copyrighted melodies).
"""

from __future__ import annotations

import math
import os
import shutil
import subprocess
import sys
import tempfile
import wave
from pathlib import Path
import numpy as np

SR = 44100


def find_ffmpeg() -> str:
    ff = shutil.which("ffmpeg")
    if ff:
        return ff
    local_app = os.environ.get("LOCALAPPDATA", "")
    if local_app:
        pkg_root = Path(local_app) / "Microsoft" / "WinGet" / "Packages"
        if pkg_root.exists():
            hits = list(pkg_root.rglob("ffmpeg.exe"))
            if hits:
                return str(hits[0])
    raise FileNotFoundError("ffmpeg.exe not found on PATH or WinGet packages.")


def midi_to_hz(note: float) -> float:
    return 440.0 * (2.0 ** ((note - 69.0) / 12.0))


def one_pole_lp(sig: np.ndarray, cutoff_hz: float) -> np.ndarray:
    rc = 1.0 / (2.0 * math.pi * max(20.0, cutoff_hz))
    dt = 1.0 / SR
    alpha = dt / (rc + dt)
    out = np.empty_like(sig)
    acc = 0.0
    for i in range(len(sig)):
        acc += alpha * (float(sig[i]) - acc)
        out[i] = acc
    return out


def fast_circular_delay_stereo(
    left: np.ndarray,
    right: np.ndarray,
    delay_l_sec: float = 0.27,
    delay_r_sec: float = 0.36,
    feedback: float = 0.34,
    wet: float = 0.24,
) -> tuple[np.ndarray, np.ndarray]:
    """Applies a gapless circular stereo ping-pong / diffuse echo wrapped across the exact loop length."""
    dl = int(round(delay_l_sec * SR))
    dr = int(round(delay_r_sec * SR))
    wl = np.zeros_like(left)
    wr = np.zeros_like(right)
    cur_l = left.copy()
    cur_r = right.copy()
    gain = 1.0
    for tap in range(1, 5):
        cur_l_next = np.roll(cur_r if tap % 2 == 1 else cur_l, dl)
        cur_r_next = np.roll(cur_l if tap % 2 == 1 else cur_r, dr)
        gain *= feedback
        wl += cur_l_next * gain
        wr += cur_r_next * gain
        cur_l, cur_r = cur_l_next, cur_r_next
    return left + wl * wet, right + wr * wet


def place_circular(buf: np.ndarray, start_idx: int, clip: np.ndarray, gain: float = 1.0) -> None:
    n = len(buf)
    m = len(clip)
    start = start_idx % n
    end = start + m
    if end <= n:
        buf[start:end] += clip * gain
    else:
        first = n - start
        buf[start:n] += clip[:first] * gain
        rem = m - first
        buf[:rem] += clip[first:first + rem] * gain


def synth_kick(dur: float = 0.24, f_start: float = 135.0, f_end: float = 42.0, punch: float = 1.0) -> np.ndarray:
    t = np.arange(int(SR * dur), dtype=np.float64) / SR
    freq = f_end + (f_start - f_end) * np.exp(-t * 28.0)
    phase = 2.0 * np.pi * np.cumsum(freq) / SR
    env = np.exp(-t * 11.5) * (1.0 - np.exp(-t * 600.0))
    click = np.exp(-t * 220.0) * np.sin(2.0 * np.pi * 1100.0 * t) * 0.22 * punch
    return np.tanh((np.sin(phase) * env + click) * 1.35)


def synth_snare(rng: np.random.Generator, dur: float = 0.20, tone_hz: float = 185.0) -> np.ndarray:
    t = np.arange(int(SR * dur), dtype=np.float64) / SR
    noise = rng.standard_normal(len(t))
    # Simple moving-average bandpass feel
    noise_bp = noise - np.roll(noise, 3) * 0.65
    body = np.sin(2.0 * np.pi * (tone_hz + 70.0 * np.exp(-t * 40.0)) * t) * np.exp(-t * 24.0)
    snap = noise_bp * np.exp(-t * 17.0) * 0.65
    return np.tanh((body * 0.7 + snap) * 1.3)


def synth_hat(rng: np.random.Generator, dur: float = 0.06, open_hat: bool = False) -> np.ndarray:
    d = 0.22 if open_hat else dur
    t = np.arange(int(SR * d), dtype=np.float64) / SR
    n = rng.standard_normal(len(t))
    hp = n - np.roll(n, 1) * 0.92
    metal = (
        np.sign(np.sin(2 * np.pi * 3270 * t)) * 0.2
        + np.sign(np.sin(2 * np.pi * 4890 * t)) * 0.2
        + hp * 0.7
    )
    decay = 13.0 if open_hat else 58.0
    return metal * np.exp(-t * decay) * 0.42


def normalize_and_encode(ffmpeg: str, left: np.ndarray, right: np.ndarray, out_ogg: Path, qscale: str = "5") -> None:
    peak = max(float(np.max(np.abs(left))), float(np.max(np.abs(right))), 1e-6)
    scale = 0.89 / peak
    l16 = np.clip(left * scale * 32767.0, -32767, 32767).astype(np.int16)
    r16 = np.clip(right * scale * 32767.0, -32767, 32767).astype(np.int16)
    interleaved = np.empty(l16.size * 2, dtype=np.int16)
    interleaved[0::2] = l16
    interleaved[1::2] = r16

    out_ogg.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as tf:
        tmp_wav = Path(tf.name)
    try:
        with wave.open(str(tmp_wav), "wb") as wf:
            wf.setnchannels(2)
            wf.setsampwidth(2)
            wf.setframerate(SR)
            wf.writeframes(interleaved.tobytes())
        cmd = [
            ffmpeg, "-y", "-hide_banner", "-loglevel", "error",
            "-i", str(tmp_wav),
            "-c:a", "libvorbis", "-qscale:a", qscale,
            str(out_ogg),
        ]
        subprocess.run(cmd, check=True)
    finally:
        tmp_wav.unlink(missing_ok=True)


def build_lobby_breakbeat(rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    """Stem 1: 128 BPM, 24 bars (45.0s exact) — 1999 Big-Beat Breakbeat & Acid Mainframe."""
    bpm = 128.0
    bars = 24
    spb = 60.0 / bpm
    step_sec = spb / 4.0  # 16th note
    dur = bars * 4.0 * spb  # 45.0s exact
    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    kick = synth_kick(0.24, 145.0, 44.0, 1.15)
    snare = synth_snare(rng, 0.21, 192.0)
    ghost = snare * 0.34
    hat_c = synth_hat(rng, 0.055, False)
    hat_o = synth_hat(rng, 0.20, True)

    # Original syncopated breakbeat 16-step pattern (distinct from any commercial track)
    kick_steps = {0, 3, 6, 10}
    snare_steps = {4, 12}
    ghost_steps = {7, 9, 15}

    total_steps = bars * 16
    for s in range(total_steps):
        bar = s // 16
        st = s % 16
        idx = int(round(s * step_sec * SR))
        # Intro/breakdown dynamics across 24-bar form
        drums_active = not (bar in (8, 9) and st >= 4)
        if drums_active:
            if st in kick_steps or (bar % 4 == 3 and st == 14):
                place_circular(left, idx, kick, 0.86)
                place_circular(right, idx, kick, 0.86)
            if st in snare_steps:
                place_circular(left, idx, snare, 0.72)
                place_circular(right, idx, snare, 0.68)
            elif st in ghost_steps and bar >= 4:
                place_circular(left, idx, ghost, 0.50)
                place_circular(right, idx, ghost, 0.56)
        if st % 2 == 0:
            place_circular(left, idx, hat_c, 0.48)
            place_circular(right, idx, hat_c, 0.36)
        elif st in (5, 13):
            place_circular(left, idx, hat_o, 0.34)
            place_circular(right, idx, hat_o, 0.46)

    # Original E-Phrygian acid bassline (E1, F1, G1, B1, C2)
    bass_notes = [28, 28, 40, 28, 29, 28, 31, 35, 28, 28, 40, 36, 35, 31, 29, 28]
    for s in range(total_steps):
        bar = s // 16
        note = bass_notes[s % 16] + (2 if (bar // 4) % 3 == 2 else 0)
        f = midi_to_hz(note)
        idx = int(round(s * step_sec * SR))
        ln = int(round(step_sec * 0.88 * SR))
        lt = np.arange(ln, dtype=np.float64) / SR
        saw = 2.0 * ((lt * f) % 1.0) - 1.0
        sub = np.sin(2.0 * np.pi * f * lt)
        env = np.exp(-lt * (9.5 if s % 4 != 2 else 5.5)) * (1.0 - np.exp(-lt * 350.0))
        # Modulated harmonic bite
        bite = np.sin(2.0 * np.pi * f * 2.0 * lt + 1.8 * env * np.sin(2.0 * np.pi * f * lt))
        clip = np.tanh((sub * 0.62 + saw * 0.28 + bite * 0.34) * env * 1.4) * 0.46
        pan = 0.08 * math.sin(s * 0.7)
        place_circular(left, idx, clip, 0.5 - pan)
        place_circular(right, idx, clip, 0.5 + pan)

    # Dark minor suspended pad swells (Em(b9) / Fmaj7#11)
    lfo = 0.5 + 0.5 * np.sin(2.0 * np.pi * t / (dur / 3.0))
    for det, pan_l, pan_r, midi_n in [
        (-0.04, 0.7, 0.3, 52),
        (0.04, 0.3, 0.7, 55),
        (-0.02, 0.6, 0.4, 59),
        (0.03, 0.4, 0.6, 60),
    ]:
        hz = midi_to_hz(midi_n + det)
        v = np.sin(2.0 * np.pi * hz * t + 0.6 * lfo * np.sin(2.0 * np.pi * hz * 2.0 * t)) * 0.085 * (0.45 + 0.55 * lfo)
        left += v * pan_l
        right += v * pan_r

    return fast_circular_delay_stereo(left, right, 3 * step_sec, 4 * step_sec, 0.32, 0.20)


def build_chateau_techno(rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    """Stem 2: 135 BPM, 24 bars (42.667s) — Reloaded Driving Cyber-Techno & Metallic Arpeggio."""
    bpm = 135.0
    bars = 24
    spb = 60.0 / bpm
    step_sec = spb / 4.0
    dur = bars * 4.0 * spb
    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    kick = synth_kick(0.22, 155.0, 45.0, 1.25)
    snare = synth_snare(rng, 0.18, 205.0)
    hat_c = synth_hat(rng, 0.045, False)
    hat_o = synth_hat(rng, 0.18, True)

    total_steps = bars * 16
    arp_pattern = [62, 65, 69, 74, 72, 69, 65, 69, 62, 67, 70, 74, 76, 70, 67, 64]  # D minor / Bb / A

    for s in range(total_steps):
        bar = s // 16
        st = s % 16
        idx = int(round(s * step_sec * SR))
        if st % 4 == 0 and not (bar in (10, 11) and st >= 8):
            place_circular(left, idx, kick, 0.88)
            place_circular(right, idx, kick, 0.88)
        if st in (4, 12) and bar >= 2:
            place_circular(left, idx, snare, 0.64)
            place_circular(right, idx, snare, 0.66)
        if st % 4 == 2:
            place_circular(left, idx, hat_o, 0.42)
            place_circular(right, idx, hat_o, 0.48)
        else:
            place_circular(left, idx, hat_c, 0.30)
            place_circular(right, idx, hat_c, 0.26)

        # Rolling 16th off-beat sub bass (D1 -> Bb0 -> G0 -> A0)
        root = [26, 26, 22, 21][(bar // 2) % 4]
        if st % 4 != 0:
            bf = midi_to_hz(root + (12 if st % 4 == 2 else 0))
            ln = int(round(step_sec * 0.82 * SR))
            lt = np.arange(ln, dtype=np.float64) / SR
            benv = np.exp(-lt * 13.0) * (1.0 - np.exp(-lt * 400.0))
            bclip = np.tanh(np.sin(2 * np.pi * bf * lt + 1.2 * benv * np.sin(2 * np.pi * bf * 2 * lt)) * benv * 1.4) * 0.42
            place_circular(left, idx, bclip, 0.5)
            place_circular(right, idx, bclip, 0.5)

        # Brushed-metal FM 16th arpeggio
        af = midi_to_hz(arp_pattern[st] + (-2 if (bar // 4) % 2 == 1 else 0))
        aln = int(round(step_sec * 0.75 * SR))
        alt = np.arange(aln, dtype=np.float64) / SR
        aenv = np.exp(-alt * 16.0) * (1.0 - np.exp(-alt * 500.0))
        mod_amt = 1.6 * (0.4 + 0.6 * math.sin(2 * math.pi * s / 64.0) ** 2)
        aclip = np.sin(2 * np.pi * af * alt + mod_amt * aenv * np.sin(2 * np.pi * af * 3.0 * alt)) * aenv * 0.20
        pan = 0.28 * math.sin(s * 0.85)
        place_circular(left, idx, aclip, 0.5 - pan)
        place_circular(right, idx, aclip, 0.5 + pan)

    # Low industrial drone on D2
    df = midi_to_hz(38.0)
    drone = np.sin(2 * np.pi * df * t + 0.5 * np.sin(2 * np.pi * t / dur * 4.0) * np.sin(2 * np.pi * df * 1.5 * t)) * 0.09
    left += drone
    right += np.roll(drone, int(0.012 * SR))
    return fast_circular_delay_stereo(left, right, 3 * step_sec, 2 * step_sec, 0.36, 0.25)


def build_architect_orchestral(rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    """Stem 3: 72 BPM, 16 bars (53.333s) — Dark Symphonic Brass Swells, Cluster Strings & Timpani."""
    bpm = 72.0
    bars = 16
    spb = 60.0 / bpm
    bar_sec = 4.0 * spb
    dur = bars * bar_sec
    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    # Deep orchestral timpani & taiko strikes
    for b in range(bars):
        for beat_off, vel, pitch in [(0.0, 0.85, 36), (1.5, 0.48, 36), (2.5, 0.62, 43), (3.5, 0.42, 37)]:
            if b % 2 == 1 and beat_off == 1.5:
                continue
            idx = int(round((b * bar_sec + beat_off * spb) * SR))
            tdur = 1.15
            tt = np.arange(int(tdur * SR), dtype=np.float64) / SR
            f0 = midi_to_hz(pitch)
            f_curve = f0 * (1.0 + 0.14 * np.exp(-tt * 14.0))
            ph = 2 * np.pi * np.cumsum(f_curve) / SR
            tenv = np.exp(-tt * 3.8) * (1.0 - np.exp(-tt * 160.0))
            rumble = one_pole_lp(rng.standard_normal(len(tt)), 160.0) * np.exp(-tt * 6.5) * 0.35
            timp = np.tanh((np.sin(ph) * 0.78 + np.sin(ph * 1.504) * 0.22 + rumble) * tenv * 1.3) * vel * 0.55
            place_circular(left, idx, timp, 0.52)
            place_circular(right, idx, timp, 0.48)

    # Low brass poly-chords (C minor -> Db major/C pedal -> F# dim/C -> G7b9) every 2 bars
    chords = [
        [36, 48, 55, 58, 63],
        [36, 49, 56, 60, 65],
        [36, 48, 54, 57, 63],
        [36, 47, 55, 56, 62],
    ]
    for phrase in range(8):
        ch = chords[phrase % 4]
        start_idx = int(round(phrase * 2 * bar_sec * SR))
        cdur = 2 * bar_sec * 1.08
        ct = np.arange(int(cdur * SR), dtype=np.float64) / SR
        # Brass crescendo-decrescendo swell envelope
        swell = np.sin(np.clip(ct / (2 * bar_sec), 0.0, 1.0) * np.pi) ** 1.15
        brass_l = np.zeros_like(ct)
        brass_r = np.zeros_like(ct)
        for vi, mn in enumerate(ch):
            hz = midi_to_hz(mn)
            # Brass-like odd+even harmonic FM stack growing brighter at peak of swell
            idx_fm = 0.5 + 2.1 * (swell ** 1.6)
            sig = np.sin(2 * np.pi * hz * ct + idx_fm * np.sin(2 * np.pi * hz * ct)) * swell * 0.14
            sig2 = np.sin(2 * np.pi * (hz * 1.0035) * ct + idx_fm * 0.9 * np.sin(2 * np.pi * (hz * 1.0035) * ct)) * swell * 0.14
            pan = (vi - 2) * 0.14
            brass_l += sig * (0.5 - pan) + sig2 * 0.25
            brass_r += sig2 * (0.5 + pan) + sig * 0.25
        place_circular(left, start_idx, brass_l, 1.0)
        place_circular(right, start_idx, brass_r, 1.0)

    # High tense polytonal cluster strings shimmer
    shimmer_env = 0.5 + 0.5 * np.sin(2 * np.pi * t / (dur / 2.0) - 0.8)
    for det, ml, mr, note in [(-0.06, 0.75, 0.25, 72), (0.05, 0.25, 0.75, 73), (0.02, 0.55, 0.45, 79)]:
        hz = midi_to_hz(note + det)
        vib = 0.0025 * np.sin(2 * np.pi * 5.2 * t)
        s_wave = np.sin(2 * np.pi * hz * (t + vib / hz)) * 0.045 * shimmer_env
        left += s_wave * ml
        right += s_wave * mr

    return fast_circular_delay_stereo(left, right, 0.41, 0.53, 0.44, 0.32)


def build_animatrix_ambient(rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    """Stem 4: 80 BPM, 16 bars (48.0s exact) — Beyond / Paradise Floating Cyber-Ambient & Glass Harmonics."""
    bpm = 80.0
    bars = 16
    spb = 60.0 / bpm
    bar_sec = 4.0 * spb
    dur = bars * bar_sec  # 48.0s exact
    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    # Warm Lydian/Dorian evolving chord beds (Fmaj9#11 -> Dm11 -> Bbmaj9 -> C6/9)
    pad_chords = [
        [41, 53, 57, 60, 64, 67, 71],
        [38, 50, 57, 60, 64, 65, 69],
        [46, 53, 58, 62, 65, 69, 72],
        [48, 55, 57, 62, 64, 67, 71],
    ]
    for ci, ch in enumerate(pad_chords):
        start_idx = int(round(ci * 4 * bar_sec * SR))
        cdur = 4 * bar_sec * 1.22
        ct = np.arange(int(cdur * SR), dtype=np.float64) / SR
        win = np.sin(np.clip(ct / cdur, 0.0, 1.0) * np.pi) ** 1.3
        pl = np.zeros_like(ct)
        pr = np.zeros_like(ct)
        for ni, mn in enumerate(ch):
            f1 = midi_to_hz(mn - 0.04)
            f2 = midi_to_hz(mn + 0.04)
            amp = 0.11 if ni == 0 else 0.065
            w1 = np.sin(2 * np.pi * f1 * ct + 0.4 * win * np.sin(2 * np.pi * f1 * 2.0 * ct)) * win * amp
            w2 = np.sin(2 * np.pi * f2 * ct + 0.4 * win * np.sin(2 * np.pi * f2 * 2.0 * ct)) * win * amp
            pl += w1
            pr += w2
        place_circular(left, start_idx, pl, 1.0)
        place_circular(right, start_idx, pr, 1.0)

    # Crystalline floating bell droplets (Koji Morimoto Beyond gravity anomaly vibe)
    bell_scale = [72, 74, 76, 79, 81, 84, 86, 88]
    total_eighths = bars * 8
    eighth_sec = spb / 2.0
    for e in range(total_eighths):
        if (e * 7 + 3) % 5 not in (0, 2):
            continue
        note = bell_scale[(e * 3 + (e // 8)) % len(bell_scale)]
        bf = midi_to_hz(note)
        idx = int(round(e * eighth_sec * SR))
        bt = np.arange(int(1.6 * SR), dtype=np.float64) / SR
        benv = np.exp(-bt * 3.2) * (1.0 - np.exp(-bt * 400.0))
        bell = (
            np.sin(2 * np.pi * bf * bt + 1.1 * np.exp(-bt * 9.0) * np.sin(2 * np.pi * bf * 2.756 * bt))
            * benv
            * 0.11
        )
        pan = 0.35 * math.sin(e * 1.3)
        place_circular(left, idx, bell, 0.5 - pan)
        place_circular(right, idx, bell, 0.5 + pan)

    # Soft heartbeat sub pulse every bar
    sub_kick = synth_kick(0.35, 78.0, 38.0, 0.35) * 0.42
    for b in range(bars):
        idx = int(round(b * bar_sec * SR))
        place_circular(left, idx, sub_kick, 0.5)
        place_circular(right, idx, sub_kick, 0.5)

    return fast_circular_delay_stereo(left, right, 0.375, 0.5625, 0.46, 0.34)


def build_detective_glitch(rng: np.random.Generator) -> tuple[np.ndarray, np.ndarray]:
    """Stem 5: 90 BPM, 20 bars (53.333s) — Watanabe Cyber-Noir Trip-Hop, Upright Sub & Telegraph Glitch."""
    bpm = 90.0
    bars = 20
    spb = 60.0 / bpm
    step_sec = spb / 4.0
    dur = bars * 4.0 * spb
    n = int(round(dur * SR))
    t = np.arange(n, dtype=np.float64) / SR
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    # Subtle dusty vinyl / CRT phosphor air texture (circularly smooth)
    air = one_pole_lp(rng.standard_normal(n), 1800.0) * 0.012
    left += air
    right += np.roll(air, 47)

    kick = synth_kick(0.28, 118.0, 40.0, 0.85)
    rim_snare = synth_snare(rng, 0.16, 240.0) * 0.82
    brush_hat = synth_hat(rng, 0.07, False) * 0.75

    total_steps = bars * 16
    for s in range(total_steps):
        st = s % 16
        # Laid-back MPC 58% swing on odd 16th steps
        swing = (0.16 * step_sec) if (st % 2 == 1) else 0.0
        idx = int(round((s * step_sec + swing) * SR))
        if st in (0, 7, 10):
            place_circular(left, idx, kick, 0.78)
            place_circular(right, idx, kick, 0.78)
        if st in (4, 12):
            place_circular(left, idx, rim_snare, 0.65)
            place_circular(right, idx, rim_snare, 0.60)
        if st % 2 == 0 or st == 15:
            place_circular(left, idx, brush_hat, 0.34)
            place_circular(right, idx, brush_hat, 0.40)

        # Typewriter / mainframe telegraph glitch micro-clicks
        if (s * 11 + 5) % 19 == 0:
            gt = np.arange(int(0.035 * SR), dtype=np.float64) / SR
            gf = 1400.0 + ((s * 211) % 1800)
            glitch = np.sin(2 * np.pi * gf * gt) * np.exp(-gt * 110.0) * 0.16
            gpan = 0.4 if (s % 2 == 0) else -0.4
            place_circular(left, idx, glitch, 0.5 - gpan)
            place_circular(right, idx, glitch, 0.5 + gpan)

    # Smoky upright minor-blues bass walk (A minor -> F7 -> Dm7 -> E7#9)
    walk_bars = [
        [33, 36, 40, 39],
        [29, 33, 36, 35],
        [38, 36, 33, 31],
        [28, 32, 35, 36],
    ]
    for b in range(bars):
        notes = walk_bars[b % 4]
        for beat in range(4):
            bf = midi_to_hz(notes[beat])
            idx = int(round((b * 4 + beat) * spb * SR))
            bt = np.arange(int(spb * 0.92 * SR), dtype=np.float64) / SR
            benv = np.exp(-bt * 4.2) * (1.0 - np.exp(-bt * 180.0))
            pluck = (np.sin(2 * np.pi * bf * bt) * 0.78 + np.sin(2 * np.pi * bf * 2.0 * bt) * np.exp(-bt * 11.0) * 0.32) * benv * 0.46
            place_circular(left, idx, pluck, 0.5)
            place_circular(right, idx, pluck, 0.5)

    # Noir Rhodes-like tremolo minor-9th chords on beat 2.5 of every 2 bars
    noir_chords = [[57, 60, 64, 67, 71], [53, 57, 60, 63, 67], [50, 53, 57, 60, 64], [52, 56, 59, 62, 67]]
    for p in range(bars // 2):
        ch = noir_chords[p % 4]
        idx = int(round((p * 8 + 1.5) * spb * SR))
        rt = np.arange(int(5.5 * spb * SR), dtype=np.float64) / SR
        renv = np.exp(-rt * 1.15) * (1.0 - np.exp(-rt * 90.0))
        trem_l = 0.72 + 0.28 * np.sin(2 * np.pi * 3.6 * rt)
        trem_r = 0.72 - 0.28 * np.sin(2 * np.pi * 3.6 * rt)
        chord_sig = np.zeros_like(rt)
        for mn in ch:
            rf = midi_to_hz(mn)
            chord_sig += np.sin(2 * np.pi * rf * rt + 0.55 * np.exp(-rt * 6.0) * np.sin(2 * np.pi * rf * 4.0 * rt)) * 0.075
        place_circular(left, idx, chord_sig * renv * trem_l, 1.0)
        place_circular(right, idx, chord_sig * renv * trem_r, 1.0)

    return fast_circular_delay_stereo(left, right, 3 * step_sec, 4 * step_sec, 0.38, 0.28)


def main() -> int:
    out_dir = (
        Path(sys.argv[1]).resolve()
        if len(sys.argv) > 1
        else (Path(__file__).resolve().parent.parent / "src" / "MatrixCalmonical" / "Assets" / "Cc0Audio")
    )
    ffmpeg = find_ffmpeg()
    rng = np.random.default_rng(19990331)  # The Matrix release date seed (1999-03-31)

    stems = [
        ("cc0_lobby_breakbeat.ogg", build_lobby_breakbeat, "6"),
        ("cc0_chateau_techno.ogg", build_chateau_techno, "6"),
        ("cc0_architect_orchestral.ogg", build_architect_orchestral, "6"),
        ("cc0_animatrix_ambient.ogg", build_animatrix_ambient, "6"),
        ("cc0_detective_glitch.ogg", build_detective_glitch, "6"),
    ]

    total_bytes = 0
    for fname, builder, qscale in stems:
        left, right = builder(rng)
        out_path = out_dir / fname
        normalize_and_encode(ffmpeg, left, right, out_path, qscale=qscale)
        sz = out_path.stat().st_size
        total_bytes += sz
        print(f"GENERATED {fname}: {sz:,} bytes ({len(left)/SR:.2f}s)")

    print(f"TOTAL_CC0_SUITE_BYTES={total_bytes:,} ({total_bytes / (1024 * 1024):.2f} MB)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
