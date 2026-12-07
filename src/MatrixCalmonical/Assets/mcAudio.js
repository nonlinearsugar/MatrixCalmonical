// MatrixCalmonical Procedural Web Audio Synth & Gapless CC0 Stem Player (MIT / CC0)
// Runs strictly when configured with enabled=true on the primary monitor WebView2 host.
(() => {
  if (window.__mcAudioInstalled) return;
  window.__mcAudioInstalled = true;

  window.__mcAudioMod = {
    active: false,
    rippleAdd: 0.0,
    bloomMul: 1.0,
    bloomAdd: 0.0,
    cycleMul: 1.0,
    maxBloom: 1.0,
  };

  let ctx = null;
  let masterGain = null;
  let activeCleanup = null;
  let activeSignature = "";
  let targetVolume = 0.55;
  let isEnabled = false;
  let isPaused = false;
  const decodedBuffers = new Map();
  let configToken = 0;

  const VOICE_BY_PRESET = {
    operator: "mainframe",
    classic: "mainframe",
    megacity: "mainframe",
    detective_noir: "noir",
    palimpsest: "mainframe",
    beyond: "meditative",
    paradise: "meditative",
    twilight: "meditative",
    neomatrixology: "meditative",
    "3d": "volumetric",
    resurrections: "volumetric",
    trinity: "volumetric",
    morpheus: "volumetric",
    bugs: "volumetric",
    second_renaissance: "archive",
    nightmare: "storm",
  };

  const ensureContext = () => {
    if (!ctx) {
      const AC = window.AudioContext || window.webkitAudioContext;
      if (!AC) return null;
      ctx = new AC();
      masterGain = ctx.createGain();
      masterGain.gain.setValueAtTime(0.0001, ctx.currentTime);
      masterGain.connect(ctx.destination);
    }
    if (ctx.state === "suspended" && isEnabled && !isPaused) {
      ctx.resume().catch(() => {});
    }
    return ctx;
  };

  const rampMasterVolume = (vol, sec = 0.8) => {
    if (!ctx || !masterGain) return;
    const now = ctx.currentTime;
    const safeVol = Math.max(0.0, Math.min(1.0, Number(vol) || 0));
    masterGain.gain.cancelScheduledValues(now);
    masterGain.gain.setValueAtTime(masterGain.gain.value, now);
    masterGain.gain.linearRampToValueAtTime(safeVol, now + Math.max(0.05, sec));
  };

  const stopActiveVoice = () => {
    if (activeCleanup) {
      const fn = activeCleanup;
      activeCleanup = null;
      try { fn(); } catch {}
    }
    activeSignature = "";
  };

  const createNoiseBuffer = (ac, seconds = 2.0, brown = true) => {
    const len = Math.floor(ac.sampleRate * seconds);
    const buf = ac.createBuffer(1, len, ac.sampleRate);
    const data = buf.getChannelData(0);
    let last = 0;
    for (let i = 0; i < len; i++) {
      const white = Math.random() * 2 - 1;
      if (brown) {
        last = (last + 0.025 * white) / 1.025;
        data[i] = last * 3.2;
      } else {
        data[i] = white * 0.4;
      }
    }
    return buf;
  };

  const startProceduralVoice = (ac, preset) => {
    const voiceKind = VOICE_BY_PRESET[String(preset || "operator").toLowerCase()] || "mainframe";
    const subRoot = ac.createGain();
    subRoot.gain.value = 0.85;
    subRoot.connect(masterGain);

    const disposables = [];
    const timers = [];

    const addOsc = (type, freq, gainVal, detune = 0, dest = subRoot) => {
      const osc = ac.createOscillator();
      const g = ac.createGain();
      osc.type = type;
      osc.frequency.value = freq;
      osc.detune.value = detune;
      g.gain.value = gainVal;
      osc.connect(g);
      g.connect(dest);
      osc.start();
      disposables.push(osc, g);
      return { osc, gain: g };
    };

    const filter = ac.createBiquadFilter();
    filter.type = "lowpass";
    filter.frequency.value = voiceKind === "meditative" ? 420 : voiceKind === "archive" ? 560 : 680;
    filter.Q.value = voiceKind === "archive" ? 3.2 : 1.4;
    filter.connect(subRoot);
    disposables.push(filter);

    // Slow filter breathing LFO
    const lfo = ac.createOscillator();
    const lfoGain = ac.createGain();
    lfo.type = "sine";
    lfo.frequency.value = voiceKind === "meditative" ? 0.07 : 0.13;
    lfoGain.gain.value = voiceKind === "meditative" ? 210 : 340;
    lfo.connect(lfoGain);
    lfoGain.connect(filter.frequency);
    lfo.start();
    disposables.push(lfo, lfoGain);

    if (voiceKind === "mainframe" || voiceKind === "noir") {
      // 60Hz CRT cathode hum + dark E-Phrygian drone + data-stream telemetry ticks
      addOsc("sine", 60.0, 0.055, 0, subRoot);
      addOsc("sawtooth", 82.41, 0.11, -5, filter);
      addOsc("sawtooth", 82.41, 0.11, +6, filter);
      addOsc("triangle", 123.47, 0.08, -3, filter);
      addOsc("sine", voiceKind === "noir" ? 146.83 : 130.81, 0.06, +4, filter);

      const tickTimer = setInterval(() => {
        if (!ctx || isPaused || !isEnabled) return;
        const cfg = window.__mcConfig || {};
        const speed = Math.max(0.2, Math.min(2.5, Number(cfg.animationSpeed) || 1.0));
        if (Math.random() > 0.45 * speed) return;
        const now = ac.currentTime;
        const o = ac.createOscillator();
        const g = ac.createGain();
        o.type = voiceKind === "noir" ? "triangle" : "sine";
        const notes = voiceKind === "noir" ? [440, 523.25, 659.25, 783.99] : [659.25, 698.46, 987.77, 1318.5];
        o.frequency.setValueAtTime(notes[(Math.random() * notes.length) | 0], now);
        g.gain.setValueAtTime(0.0001, now);
        g.gain.linearRampToValueAtTime(0.035, now + 0.006);
        g.gain.exponentialRampToValueAtTime(0.0001, now + 0.075);
        o.connect(g);
        g.connect(subRoot);
        o.start(now);
        o.stop(now + 0.085);
      }, 170);
      timers.push(tickTimer);
    } else if (voiceKind === "meditative") {
      // Floating Lydian harmonic pad + crystalline bell droplets
      addOsc("sine", 65.41, 0.16, 0, subRoot);
      addOsc("triangle", 130.81, 0.09, -6, filter);
      addOsc("triangle", 196.0, 0.08, +6, filter);
      addOsc("sine", 246.94, 0.06, -3, filter);
      addOsc("sine", 293.66, 0.05, +4, filter);

      const bellTimer = setInterval(() => {
        if (!ctx || isPaused || !isEnabled || Math.random() > 0.42) return;
        const now = ac.currentTime;
        const bellNotes = [523.25, 587.33, 659.25, 783.99, 987.77, 1174.66];
        const freq = bellNotes[(Math.random() * bellNotes.length) | 0];
        const o = ac.createOscillator();
        const g = ac.createGain();
        o.type = "sine";
        o.frequency.setValueAtTime(freq, now);
        g.gain.setValueAtTime(0.0001, now);
        g.gain.linearRampToValueAtTime(0.045, now + 0.02);
        g.gain.exponentialRampToValueAtTime(0.0001, now + 1.45);
        o.connect(g);
        g.connect(subRoot);
        o.start(now);
        o.stop(now + 1.5);
      }, 950);
      timers.push(bellTimer);
    } else if (voiceKind === "volumetric") {
      // 3D Construct doppler air sweep + deep brushed-metal sub harmonics
      addOsc("sine", 55.0, 0.18, 0, subRoot);
      addOsc("sawtooth", 110.0, 0.09, -7, filter);
      addOsc("sawtooth", 164.81, 0.08, +7, filter);
      const noiseSrc = ac.createBufferSource();
      noiseSrc.buffer = createNoiseBuffer(ac, 3.0, true);
      noiseSrc.loop = true;
      const bp = ac.createBiquadFilter();
      bp.type = "bandpass";
      bp.frequency.value = 320;
      bp.Q.value = 2.2;
      const ng = ac.createGain();
      ng.gain.value = 0.09;
      noiseSrc.connect(bp);
      bp.connect(ng);
      ng.connect(subRoot);
      noiseSrc.start();
      disposables.push(noiseSrc, bp, ng);
    } else if (voiceKind === "archive") {
      // Zion Archive Coptic modal fifths brass-timbre drone
      addOsc("sine", 73.42, 0.17, 0, subRoot);
      addOsc("sawtooth", 146.83, 0.11, -4, filter);
      addOsc("sawtooth", 220.0, 0.10, +4, filter);
      addOsc("triangle", 293.66, 0.07, 0, filter);
    } else if (voiceKind === "storm") {
      // Sentinel Storm ominous sub-drone + procedural low-pass thunder rumbles
      addOsc("sine", 49.0, 0.19, 0, subRoot);
      addOsc("sawtooth", 98.0, 0.10, -8, filter);
      addOsc("sawtooth", 103.83, 0.08, +8, filter);
      const thunderBuf = createNoiseBuffer(ac, 3.2, true);
      const thunderTimer = setInterval(() => {
        if (!ctx || isPaused || !isEnabled || Math.random() > 0.35) return;
        const now = ac.currentTime;
        const src = ac.createBufferSource();
        src.buffer = thunderBuf;
        const lp = ac.createBiquadFilter();
        lp.type = "lowpass";
        lp.frequency.setValueAtTime(240, now);
        lp.frequency.exponentialRampToValueAtTime(65, now + 2.6);
        const tg = ac.createGain();
        tg.gain.setValueAtTime(0.001, now);
        tg.gain.linearRampToValueAtTime(0.32, now + 0.14);
        tg.gain.exponentialRampToValueAtTime(0.001, now + 2.8);
        src.connect(lp);
        lp.connect(tg);
        tg.connect(subRoot);
        src.start(now);
        src.stop(now + 2.9);
      }, 3600);
      timers.push(thunderTimer);
    }

    return () => {
      for (const t of timers) clearInterval(t);
      for (const node of disposables) {
        try { if (typeof node.stop === "function") node.stop(); } catch {}
        try { node.disconnect(); } catch {}
      }
      try { subRoot.disconnect(); } catch {}
    };
  };

  const startCc0StemVoice = async (ac, stemUrl, myToken) => {
    let audioBuf = decodedBuffers.get(stemUrl);
    if (!audioBuf) {
      const resp = await fetch(stemUrl);
      if (!resp.ok) throw new Error(`Failed loading stem ${stemUrl}: ${resp.status}`);
      const arr = await resp.arrayBuffer();
      audioBuf = await ac.decodeAudioData(arr);
      decodedBuffers.set(stemUrl, audioBuf);
    }
    if (myToken !== configToken || !isEnabled) return null;

    const src = ac.createBufferSource();
    src.buffer = audioBuf;
    src.loop = true;
    const g = ac.createGain();
    g.gain.value = 1.0;
    src.connect(g);
    g.connect(masterGain);
    src.start();
    return () => {
      try { src.stop(); } catch {}
      try { src.disconnect(); } catch {}
      try { g.disconnect(); } catch {}
    };
  };

  window.__mcConfigureAudio = async (opts) => {
    const myToken = ++configToken;
    if (!opts || !opts.enabled || opts.mode === "off") {
      isEnabled = false;
      if (ctx && masterGain) {
        rampMasterVolume(0.0, 0.25);
      }
      stopActiveVoice();
      return true;
    }

    isEnabled = true;
    targetVolume = Math.max(0.0, Math.min(1.0, Number(opts.volume ?? 0.55)));
    const mode = String(opts.mode || "procedural").toLowerCase();
    const preset = String(opts.preset || "operator").toLowerCase();
    const stemUrl = String(opts.stemUrl || "audio/cc0_lobby_breakbeat.ogg");
    const nextSig = mode === "cc0" ? `cc0:${stemUrl}` : `proc:${VOICE_BY_PRESET[preset] || "mainframe"}`;

    const ac = ensureContext();
    if (!ac) return false;

    if (nextSig !== activeSignature) {
      stopActiveVoice();
      if (mode === "cc0") {
        try {
          const cleanup = await startCc0StemVoice(ac, stemUrl, myToken);
          if (myToken !== configToken) {
            if (cleanup) cleanup();
            return true;
          }
          activeCleanup = cleanup;
          activeSignature = nextSig;
        } catch {
          if (myToken === configToken) {
            activeCleanup = startProceduralVoice(ac, preset);
            activeSignature = `proc:${VOICE_BY_PRESET[preset] || "mainframe"}`;
          }
        }
      } else {
        activeCleanup = startProceduralVoice(ac, preset);
        activeSignature = nextSig;
      }
    }

    rampMasterVolume(isPaused ? 0.0 : targetVolume, 0.75);
    return true;
  };

  window.__mcSetAudioPaused = (paused) => {
    isPaused = !!paused;
    if (!ctx || !masterGain) return;
    if (isPaused) {
      rampMasterVolume(0.0, 0.25);
      setTimeout(() => {
        if (isPaused && ctx && ctx.state === "running") {
          ctx.suspend().catch(() => {});
        }
      }, 280);
    } else if (isEnabled) {
      if (ctx.state === "suspended") {
        ctx.resume().catch(() => {});
      }
      rampMasterVolume(targetVolume, 0.6);
    }
  };

  window.__mcUpdateAudioEnvelope = (env) => {
    const mod = window.__mcAudioMod;
    if (!env || !env.active) {
      mod.active = false;
      mod.rippleAdd = 0.0;
      mod.bloomMul = 1.0;
      mod.bloomAdd = 0.0;
      mod.cycleMul = 1.0;
      return;
    }
    const bass = Math.max(0.0, Math.min(1.0, Number(env.bass) || 0));
    const mid = Math.max(0.0, Math.min(1.0, Number(env.mid) || 0));
    const onset = Math.max(0.0, Math.min(1.0, Number(env.onset) || 0));
    const strength = Math.max(0.0, Math.min(1.0, Number(env.strength) || 0.5));
    const maxBloom = Math.max(0.05, Math.min(1.0, Number(env.maxBloom) || 1.0));

    mod.active = true;
    mod.maxBloom = maxBloom;
    mod.rippleAdd = (bass * 0.34 + onset * 0.28) * strength;
    mod.bloomMul = 1.0 + (bass * 0.38 + mid * 0.22) * strength;
    mod.bloomAdd = onset * 0.09 * strength;
    mod.cycleMul = 1.0 + (mid * 0.65 + onset * 0.45) * strength;
  };
})();
