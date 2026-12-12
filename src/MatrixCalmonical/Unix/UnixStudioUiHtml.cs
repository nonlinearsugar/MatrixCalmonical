namespace MatrixCalmonical;

/// <summary>
/// Full dark-emerald two-column MatrixCalmonical Settings Studio, First-Launch Welcome Chooser, and 7-Step Auto-Rotating
/// Demo &amp; Setup Wizard UI for Linux (WebKit2GTK / Chromium) and macOS (AppKit WKWebView).
/// </summary>
internal static class UnixStudioUiHtml
{
    public static string Build(string baseTokenUrl, bool forceWizardOnOpen) => $$"""
<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1, viewport-fit=cover" />
  <title>MatrixCalmonical — Screensaver Settings</title>
  <style>
    :root {
      --bg: #0B0F0D;
      --card: #131B16;
      --input: #19241E;
      --border: #263B2F;
      --text: #E8F3EC;
      --muted: #8BA597;
      --accent: #00E676;
      --accent-dim: #00C853;
    }
    * { box-sizing: border-box; }
    html, body {
      margin: 0; padding: 0; width: 100%; height: 100%;
      background: var(--bg); color: var(--text);
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, Ubuntu, sans-serif;
      font-size: 13px; overflow: hidden; user-select: none;
    }
    .shell { display: grid; grid-template-rows: 1fr auto; height: 100vh; padding: 14px; gap: 10px; }
    .columns { display: grid; grid-template-columns: 430px 1fr; gap: 14px; min-height: 0; }
    .left-col { display: grid; grid-template-rows: auto 272px auto 1fr; gap: 8px; min-height: 0; }
    .right-col { min-height: 0; overflow-y: auto; padding-right: 4px; }
    .card {
      background: var(--card); border: 1px solid var(--border);
      border-radius: 6px; padding: 12px; margin-bottom: 10px;
    }
    .brand-row { display: flex; justify-content: space-between; align-items: center; }
    .brand-title { font-size: 18px; font-weight: 700; color: var(--accent); letter-spacing: 0.03em; }
    .badge {
      font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
      font-size: 11px; color: #A8DBC0; background: #132219;
      border: 1px solid var(--border); border-radius: 4px; padding: 2px 7px;
    }
    .stamp { font-family: ui-monospace, Menlo, Consolas, monospace; font-size: 11px; color: #9BC2AC; margin-top: 2px; }
    .sub-hint { font-size: 11px; color: var(--muted); }
    .preview-frame-wrap {
      background: #000; border: 1px solid var(--border); border-radius: 6px; overflow: hidden; position: relative;
    }
    .preview-frame-wrap iframe { width: 100%; height: 100%; border: 0; display: block; }
    .sec-title { color: var(--accent); font-size: 12.5px; font-weight: 700; letter-spacing: 0.03em; margin: 0 0 5px; text-transform: uppercase; }
    .sec-hint { color: var(--muted); font-size: 11px; margin: 0 0 10px; line-height: 1.4; }
    .btn {
      background: #1B2821; color: var(--text); border: 1px solid #2E4A3B;
      border-radius: 4px; padding: 6px 12px; font-size: 12px; cursor: pointer;
    }
    .btn:hover { border-color: var(--accent); }
    .btn-primary { background: var(--accent-dim); color: #04140B; border-color: var(--accent); font-weight: 700; }
    .btn-outline { background: #143322; color: #7CFFB9; border-color: var(--accent); font-weight: 600; }
    .btn-row { display: flex; flex-wrap: wrap; gap: 6px; }
    select, input[type="text"] {
      width: 100%; height: 30px; background: var(--input); color: var(--text);
      border: 1px solid #2B4637; border-radius: 4px; padding: 3px 8px; font-size: 12.5px;
    }
    input[type="range"] { width: 100%; accent-color: var(--accent); cursor: pointer; }
    .ctrl-row { display: grid; grid-template-columns: 195px 1fr 56px; align-items: center; gap: 10px; margin: 6px 0; }
    .ctrl-row-2 { display: grid; grid-template-columns: 195px 1fr; align-items: center; gap: 10px; margin: 6px 0; }
    .ctrl-label { font-weight: 500; }
    .ctrl-sub { font-size: 10.5px; color: #759182; display: block; }
    .ctrl-val { text-align: right; color: var(--muted); font-family: ui-monospace, Menlo, Consolas, monospace; font-size: 11.5px; }
    .chk-row { display: flex; align-items: center; gap: 8px; margin: 6px 0; cursor: pointer; }
    .chk-row input { accent-color: var(--accent); width: 15px; height: 15px; }
    .mode-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; margin-bottom: 10px; }
    .mode-card, .wiz-card {
      background: #16201B; border: 1px solid #2A4235; border-radius: 5px; padding: 10px 12px; cursor: pointer; text-align: left;
    }
    .mode-card.active, .wiz-card.active { background: #163524; border: 1.5px solid var(--accent); }
    .wiz-card { margin-bottom: 7px; display: flex; justify-content: space-between; align-items: flex-start; gap: 10px; }
    .wiz-title { font-weight: 700; font-size: 13px; color: var(--text); margin-bottom: 2px; }
    .wiz-sub { font-size: 11.5px; color: var(--muted); }
    .mon-list { overflow-y: auto; max-height: 100%; }
    .mon-item {
      background: var(--input); border: 1px solid var(--border); border-radius: 4px;
      padding: 8px; margin-bottom: 6px; display: grid; grid-template-columns: 1fr 125px; gap: 8px; align-items: center;
    }
    .banner { background: #13261C; border: 1px solid #294A38; border-radius: 5px; padding: 9px 10px; margin: 8px 0; }
    .progress-track { height: 3px; background: #1A3325; border-radius: 2px; overflow: hidden; margin-top: 5px; }
    .progress-fill { height: 100%; background: var(--accent); width: 0%; transition: width 0.09s linear; }
    .footer { display: flex; justify-content: space-between; align-items: center; padding-top: 6px; border-top: 1px solid #1B2921; }
    .hidden { display: none !important; }
    .modal-backdrop {
      position: fixed; inset: 0; background: rgba(0,0,0,0.72); display: flex; align-items: center; justify-content: center; z-index: 50;
    }
    .modal {
      background: var(--card); border: 1px solid var(--accent); border-radius: 8px;
      width: min(760px, 92vw); max-height: 82vh; display: flex; flex-direction: column; padding: 16px;
    }
    .modal pre {
      overflow: auto; background: #0A100D; padding: 12px; border-radius: 4px;
      font-family: ui-monospace, Menlo, Consolas, monospace; font-size: 11.5px; color: #C9E4D5; user-select: text;
    }
    @media (max-width: 900px) {
      html, body { height: auto; min-height: 100%; overflow-y: auto; -webkit-overflow-scrolling: touch; }
      .shell {
        display: flex; flex-direction: column; height: auto; min-height: 100vh;
        padding: max(12px, env(safe-area-inset-top)) max(12px, env(safe-area-inset-right)) max(16px, env(safe-area-inset-bottom)) max(12px, env(safe-area-inset-left));
      }
      .columns { display: flex; flex-direction: column; }
      .left-col { display: flex; flex-direction: column; }
      .preview-frame-wrap { height: 220px; flex: none; }
      .right-col { overflow-y: visible; padding-right: 0; }
      .ctrl-row { grid-template-columns: 1fr 62px; row-gap: 4px; }
      .ctrl-row > input[type="range"] { grid-column: 1 / -1; order: 3; height: 28px; }
      .ctrl-row-2, .mon-item, .mode-grid { grid-template-columns: 1fr; }
      .btn { padding: 8px 13px; font-size: 13px; }
      select, input[type="text"] { height: 36px; font-size: 14px; }
      .footer { flex-direction: column; align-items: stretch; gap: 8px; }
      .footer .btn-row { justify-content: flex-end; }
    }
  </style>
</head>
<body>
  <div class="shell">
    <div class="columns">
      <!-- Left Column: Live GPU Preview & Probed Monitors -->
      <div class="left-col">
        <div>
          <div class="brand-row">
            <span class="brand-title">MATRIX CALMONICAL</span>
            <span id="verBadge" class="badge">v1.7.0</span>
          </div>
          <div id="buildStamp" class="stamp">Build: —</div>
          <div id="platformHint" class="sub-hint">Live GPU preview · adjustments apply instantly</div>
        </div>

        <div class="preview-frame-wrap">
          <iframe id="previewFrame" title="MatrixCalmonical Live GPU Preview"></iframe>
        </div>

        <div class="card" style="margin-bottom:0">
          <div id="demoBanner" class="banner hidden" style="margin-top:0;border-color:var(--accent)">
            <div class="brand-row">
              <span style="font-size:10px;font-weight:700;color:var(--accent)">⟳ LIVE DEMO ROTATION</span>
              <span id="demoStepHint" style="font-size:10px;color:#9BC2AC">Auto-cycling (3.6s)</span>
            </div>
            <div id="demoTitle" style="font-weight:600;font-size:12px;margin-top:2px">Calm Ambient · Operator</div>
            <div class="progress-track"><div id="demoBar" class="progress-fill"></div></div>
          </div>

          <div id="previewStatus" class="sub-hint" style="margin-bottom:6px">Initializing GPU Preview...</div>
          <label class="chk-row">
            <input type="checkbox" id="simOledChk" />
            <span>Simulate OLED Protection in Preview (2D orbit / 3D drift &amp; nit caps)</span>
          </label>
          <div class="btn-row" style="margin-top:8px">
            <button class="btn btn-primary" id="testFsBtn">Test Fullscreen (/s)</button>
            <button class="btn btn-outline" id="openWizBtn">✦ Demo &amp; Wizard</button>
            <button class="btn" id="installBtn">Install App / CLI</button>
            <button class="btn" id="auditionBtn">🔇 Audition: OFF</button>
            <button class="btn" id="creditsBtn">MIT Credits</button>
          </div>
        </div>

        <div class="card" style="margin-bottom:0;display:flex;flex-direction:column;min-height:0">
          <div class="sec-title">Detected Monitors &amp; Panel Protection</div>
          <div class="sec-hint" style="margin-bottom:6px">Hardware-probed panel type, refresh rate &amp; HiDPI scale per display.</div>
          <div id="monitorsList" class="mon-list"></div>
        </div>
      </div>

      <!-- Right Column: Welcome / 7-Step Wizard / Full Manual Studio -->
      <div class="right-col">
        <!-- 1. Welcome Chooser -->
        <div id="welcomePanel" class="card hidden" style="padding:20px">
          <span class="badge" style="color:var(--accent);border-color:var(--accent)">WELCOME · CHOOSE HOW TO PROCEED</span>
          <h2 style="margin:10px 0 6px;font-size:20px">How would you like to set up MatrixCalmonical?</h2>
          <p class="sec-hint" style="font-size:12px">Live GPU digital rain is already running on the left and your displays have been probed automatically.</p>
          <div class="wiz-card active" id="welStartWiz" style="margin-top:14px">
            <div>
              <div class="wiz-title" style="color:var(--accent);font-size:14px">✦ Launch Interactive Demo &amp; 7-Step Setup Wizard</div>
              <div class="wiz-sub">Rotates live previews of pacing, all 16 Matrix &amp; Animatrix worlds, glyph scale, phosphor hues, OLED care, and 100% local tag-indexed audio.</div>
            </div>
            <span class="badge">RECOMMENDED</span>
          </div>
          <div class="wiz-card" id="welDefaults">
            <div>
              <div class="wiz-title">✓ Use Recommended Defaults (Calm Ambient Operator)</div>
              <div class="wiz-sub">Applies peaceful Calm Ambient 1999 Operator defaults with automatic per-monitor OLED burn-in protection.</div>
            </div>
          </div>
          <div class="wiz-card" id="welManual">
            <div>
              <div class="wiz-title">⚙ Go Full Manual (Advanced Settings Studio)</div>
              <div class="wiz-sub">Jump straight to all 15 shader sliders, 1:1 Canonical toggle, HSL color controls, and per-mode local music library pairing.</div>
            </div>
          </div>
        </div>

        <!-- 2. Interactive 7-Step Auto-Rotating Demo Wizard -->
        <div id="wizardPanel" class="card hidden">
          <div class="brand-row" style="margin-bottom:10px;flex-wrap:wrap;gap:6px">
            <div class="btn-row" id="wizTabs"></div>
            <div class="btn-row">
              <button class="btn" id="wizDefaultsBtn">Use Full Defaults</button>
              <button class="btn" id="wizToManualBtn">Cancel → Full Manual</button>
            </div>
          </div>
          <div class="banner" style="display:flex;justify-content:space-between;align-items:center;gap:8px">
            <button class="btn btn-outline" id="wizRotateToggle">⟳ Auto-Rotate Demo: ON</button>
            <span id="wizRotateHint" class="sub-hint" style="flex:1">Cycling options live every 3.6s — click any card below to lock it in.</span>
            <div class="btn-row">
              <button class="btn" id="wizPrevOpt">◀ Prev</button>
              <button class="btn" id="wizNextOpt">Next ▶</button>
            </div>
          </div>
          <div id="wizStepTag" class="sec-title" style="margin-top:10px">STEP 1 OF 7</div>
          <h3 id="wizStepTitle" style="margin:2px 0 4px;font-size:17px">How calm or intense should the rain feel?</h3>
          <div id="wizStepSub" class="sec-hint"></div>
          <div id="wizCards"></div>
          <div id="wizAudioExtras" class="banner hidden">
            <div class="sec-title">Local Mode Pairing &amp; Audio-Reactive Rain</div>
            <div class="ctrl-row-2">
              <span class="ctrl-label">Local Music Folder / .m3u8</span>
              <div style="display:flex;flex-wrap:wrap;gap:6px">
                <input type="text" id="wizMusicPath" placeholder="~/Music" style="flex:1;min-width:160px" />
                <button class="btn" id="wizScanBtn" type="button">⟳ Scan</button>
                <button class="btn btn-outline hidden" id="wizPickDeviceBtn" type="button">📁 Device Music</button>
                <button class="btn btn-outline hidden" id="wizImportFilesBtn" type="button">🎵 Import Tracks</button>
              </div>
            </div>
            <label class="chk-row"><input type="checkbox" id="wizBeatChk" /><span>Audio-Reactive Rain (Web Audio 3-band FFT pulses ripples &amp; glow)</span></label>
            <label class="chk-row"><input type="checkbox" id="wizHudChk" /><span>Show OLED-orbiting CRT 'NOW PLAYING' terminal ticker on primary display</span></label>
          </div>
          <div id="wizSummaryBox" class="banner hidden"></div>
          <div class="brand-row" style="margin-top:12px">
            <button class="btn" id="wizPrevStep">← Previous Step</button>
            <div class="btn-row">
              <button class="btn btn-primary" id="wizNextStep">Next Step →</button>
              <button class="btn btn-primary hidden" id="wizFinishBtn">Save &amp; Finish ✓</button>
            </div>
          </div>
        </div>

        <!-- 3. Full Manual Settings Studio -->
        <div id="manualPanel">
          <div class="card">
            <div class="brand-row" style="margin-bottom:6px">
              <span class="sec-title" style="margin:0">Behavior Mode, Film Preset &amp; Renderer</span>
              <button class="btn btn-outline" id="manualWizBtn" style="padding:3px 10px;font-size:11px">✦ Guided Demo &amp; Wizard</button>
            </div>
            <div class="mode-grid">
              <div class="mode-card active" id="modeCalmCard">
                <div class="wiz-title">Calm Ambient (Default)</div>
                <div class="wiz-sub">Relaxed speed, spacious density &amp; soft non-flashing waves</div>
              </div>
              <div class="mode-card" id="modeCanonCard">
                <div class="wiz-title">1:1 Canonical (Rezmason)</div>
                <div class="wiz-sub">Authentic upstream film speed, dense streams &amp; crisp bloom</div>
              </div>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">Matrix / Animatrix Preset</span><span class="ctrl-sub">16 film, Animatrix, 3D &amp; lore modes</span></div>
              <select id="presetSel"></select>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">Glyph Font Override</span><span class="ctrl-sub">Swap character alphabet</span></div>
              <select id="fontSel"></select>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">GPU Shader Backend</span><span class="ctrl-sub">WebGL2 (regl) or WebGPU</span></div>
              <select id="rendererSel">
                <option value="regl">WebGL 2.0 (regl — Recommended, instant hot-swap)</option>
                <option value="webgpu">WebGPU (WGSL compute pipeline, auto-fallback to WebGL2)</option>
              </select>
            </div>
          </div>

          <div class="card">
            <div class="sec-title">100% Local Audio, Tag-Indexed Music Library &amp; Per-Mode Pairing</div>
            <div class="sec-hint">100% offline &amp; local: off by default, primary monitor only, stops immediately when monitors enter sleep, and stays silent if another app is already playing sound.</div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">Local Audio Engine</span><span class="ctrl-sub">Primary display only · Off by default</span></div>
              <select id="audioModeSel">
                <option value="Off">Off — Silent Screensaver (Default)</option>
                <option value="LocalMusicLibrary">Local Music Collection — Tag-Indexed Library &amp; Playlists (BYOA)</option>
                <option value="BundledCc0Stems">Bundled 5-Track CC0 Matrix Suite (100% Offline, Mode-Matched)</option>
                <option value="ProceduralSynth">Procedural Matrix Mainframe Synth (0 KB Generative Web Audio)</option>
              </select>
            </div>

            <div class="banner">
              <div class="brand-row" style="margin-bottom:4px">
                <span id="modeMusicHdr" style="font-size:10.5px;font-weight:700;color:var(--accent)">ACTIVE MODE MUSIC</span>
                <button class="btn" id="resetModeMusicBtn" style="padding:2px 8px;font-size:10.5px">↺ Reset Mode Music</button>
              </div>
              <div id="modeMusicResolved" style="font-size:11.5px;color:#D6ECE0"></div>
              <label class="chk-row" style="margin-bottom:0">
                <input type="checkbox" id="lockGlobalMusicChk" />
                <span style="font-size:11.5px">Apply music override globally across all 16 modes (instead of per-mode pairing)</span>
              </label>
            </div>

            <div id="localLibPanel" class="hidden">
              <div class="ctrl-row-2">
                <div><span class="ctrl-label">Local Music Root / Playlist</span><span class="ctrl-sub">FLAC, MP3, M4A, OGG, Opus, WAV, WMA, M3U8</span></div>
                <div style="display:flex;flex-wrap:wrap;gap:6px">
                  <input type="text" id="localPathInput" placeholder="~/Music or /path/to/playlist.m3u8" style="flex:1;min-width:170px" />
                  <button class="btn" id="scanLibBtn" type="button">⟳ Scan</button>
                  <button class="btn btn-outline hidden" id="pickDeviceMusicBtn" type="button">📁 Device Music</button>
                  <button class="btn btn-outline hidden" id="importAudioFilesBtn" type="button">🎵 Import Tracks</button>
                </div>
              </div>
              <div id="localIndexStatus" class="banner" style="background:#101D16;color:#9CE6BE;font-size:11px"></div>
              <div class="ctrl-row-2">
                <div><span class="ctrl-label">Mode Library Rule</span><span class="ctrl-sub">Per-mode tag matching or override</span></div>
                <select id="modeFilterKindSel">
                  <option value="AutoSoundtrackMatch">Auto — Match Active Mode's Matrix / Animatrix Cue &amp; Mood Tags</option>
                  <option value="Album">Album — Play a Specific Indexed Album for This Mode</option>
                  <option value="Artist">Artist / Composer — Play a Specific Indexed Artist for This Mode</option>
                  <option value="Genre">Genre — Play a Specific Indexed Genre for This Mode</option>
                  <option value="PlaylistOrPath">Custom Path / .m3u8 Playlist — Dedicated Folder or File for This Mode</option>
                  <option value="AllLibraryTracks">Full Library — Play Across All Indexed Tracks</option>
                </select>
              </div>
              <div class="ctrl-row-2" id="modeDetailRow">
                <div><span class="ctrl-label" id="modeDetailLbl">Soundtrack Tag Profile</span><span class="ctrl-sub">Title, Album, Artist &amp; Composer tags</span></div>
                <div>
                  <select id="modeCatalogSel"></select>
                  <select id="modeFacetSel" class="hidden"></select>
                  <input type="text" id="modeCustomPathInput" class="hidden" placeholder="/path/to/mode.m3u8" />
                </div>
              </div>
              <label class="chk-row"><input type="checkbox" id="shuffleLocalChk" /><span>Prioritize mode-matched tracks in album/track order, then shuffle remaining tracks</span></label>
            </div>

            <div id="cc0SubPanel" class="hidden">
              <div class="ctrl-row-2">
                <div><span class="ctrl-label">Built-In CC0 Stem for Mode</span><span class="ctrl-sub">Mode-matched 100% offline loop</span></div>
                <select id="modeCc0Sel"></select>
              </div>
            </div>

            <div class="ctrl-row">
              <div><span class="ctrl-label">Screensaver Audio Volume</span><span class="ctrl-sub">Volume for Local Library, CC0 &amp; Synth</span></div>
              <input type="range" id="volSlider" min="0" max="1" step="0.01" />
              <span class="ctrl-val" id="volVal">55%</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Beat-Reactivity Strength</span><span class="ctrl-sub">Ripple &amp; glow pulse (OLED-capped)</span></div>
              <input type="range" id="reactSlider" min="0.10" max="1" step="0.01" />
              <span class="ctrl-val" id="reactVal">50%</span>
            </div>
            <label class="chk-row"><input type="checkbox" id="respectAudioChk" /><span>Suppress screensaver audio launch if another app is already playing sound (OS CoreAudio / PipeWire / ALSA)</span></label>
            <label class="chk-row"><input type="checkbox" id="beatSyncChk" /><span>Audio-Reactive Rain — pulse ripples &amp; glow live to playing audio (3-band FFT)</span></label>
            <label class="chk-row"><input type="checkbox" id="hudChk" /><span>Show OLED-orbiting CRT 'NOW PLAYING' tag ticker on primary monitor</span></label>
          </div>

          <div class="card">
            <div class="sec-title">Rain Geometry, Motion &amp; Shader Controls</div>
            <div id="slidersBox"></div>
            <label class="chk-row"><input type="checkbox" id="glyphFlipChk" /><span>Mirror / Flip Glyphs Horizontally (Authentic backwards katakana)</span></label>
          </div>

          <div class="card">
            <div class="sec-title">Color Palette Override</div>
            <label class="chk-row"><input type="checkbox" id="customColorChk" /><span>Enable Custom Palette &amp; Cursor Hue</span></label>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Hue (0°–360°)</span></div>
              <input type="range" id="hueSlider" min="0" max="360" step="1" />
              <span class="ctrl-val" id="hueVal">120°</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Saturation</span></div>
              <input type="range" id="satSlider" min="0" max="1" step="0.01" />
              <span class="ctrl-val" id="satVal">0.90</span>
            </div>
            <div class="btn-row" style="margin-top:6px">
              <button class="btn swatch" data-h="140" data-s="0.85">1999 Phosphor</button>
              <button class="btn swatch" data-h="110" data-s="0.92">Reloaded Green</button>
              <button class="btn swatch" data-h="42" data-s="0.95">Amber Gold</button>
              <button class="btn swatch" data-h="0" data-s="0.95">Red Pill</button>
              <button class="btn swatch" data-h="185" data-s="0.90">Cyber Cyan</button>
            </div>
          </div>

          <div class="card">
            <div class="sec-title">Power Efficiency &amp; OLED Panel Protection</div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">GPU Power Profile</span><span class="ctrl-sub">Auto switches on battery power</span></div>
              <select id="powerModeSel">
                <option value="Auto">Auto (AC = 120Hz+ Perf, Battery = Low-Power Efficiency)</option>
                <option value="Performance">High Performance (Native 120Hz–240Hz, 1.0x Resolution)</option>
                <option value="Efficiency">Low-Power Efficiency (45 FPS Cap, 0.60x Resolution)</option>
              </select>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Blank After (min)</span><span class="ctrl-sub">0 = Continuous</span></div>
              <input type="range" id="blankSlider" min="0" max="120" step="5" />
              <span class="ctrl-val" id="blankVal">Off</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">OLED 2D Orbit X (±px)</span></div>
              <input type="range" id="orbitXSlider" min="0" max="90" step="1" />
              <span class="ctrl-val" id="orbitXVal">±28px</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">OLED 2D Orbit Y (±px)</span></div>
              <input type="range" id="orbitYSlider" min="0" max="60" step="1" />
              <span class="ctrl-val" id="orbitYVal">±20px</span>
            </div>
          </div>
        </div>
      </div>
    </div>

    <div class="footer">
      <span id="footerPath" class="sub-hint">Zero-daemon standalone · 100% local &amp; offline · Engine: Rezmason/matrix (MIT)</span>
      <div class="btn-row">
        <button class="btn" id="resetAllBtn">Reset Defaults</button>
        <button class="btn" id="cancelBtn">Close</button>
        <button class="btn btn-primary" id="saveCloseBtn">Save &amp; Close</button>
      </div>
    </div>
  </div>

  <div id="creditsModal" class="modal-backdrop hidden">
    <div class="modal">
      <div class="brand-row" style="margin-bottom:8px">
        <span class="sec-title" style="margin:0">Third-Party Open-Source Notices (MIT &amp; CC0 1.0)</span>
        <button class="btn" id="closeCreditsBtn">Close</button>
      </div>
      <pre id="creditsPre"></pre>
    </div>
  </div>

  <script>
  (() => {
    const BASE = '{{baseTokenUrl}}';
    const FORCE_WIZ = {{(forceWizardOnOpen ? "true" : "false")}};
    const SLIDERS = [
      ['symbolSizeDip', 'Glyph Scale (DIP px)', 'Uniform character size across DPIs', 5, 28, 0.5, v => v.toFixed(1) + 'px', true],
      ['animationSpeed', 'Master Animation Speed', 'Overall time multiplier', 0.15, 2.5, 0.05, v => v.toFixed(2) + 'x', false],
      ['density', 'Stream Density', 'Active column fill ratio', 0.15, 1.5, 0.05, v => v.toFixed(2), false],
      ['fallSpeed', 'Raindrop Fall Speed', 'Vertical cascade velocity', 0.02, 1.5, 0.01, v => v.toFixed(2), false],
      ['cycleSpeed', 'Glyph Mutation Rate', 'Symbol cycling speed', 0.0005, 0.08, 0.0005, v => v.toFixed(4), false],
      ['raindropLength', 'Trail Length', 'Phosphor decay tail length', 0.2, 3.0, 0.05, v => v.toFixed(2), false],
      ['bloomSize', 'Phosphor Bloom Radius', 'Halo spread', 0.0, 0.8, 0.02, v => v.toFixed(2), true],
      ['bloomStrength', 'Phosphor Bloom Intensity', 'OLED-capped automatically', 0.0, 1.0, 0.02, v => v.toFixed(2), false],
      ['rippleSpeed', 'Ripple / Wave Speed', 'Pulse wave speed', 0.0, 0.6, 0.01, v => v.toFixed(2), false],
      ['rippleIntensity', 'Ripple / Wave Intensity', 'Pulse brightness', 0.0, 1.0, 0.02, v => v.toFixed(2), false],
      ['ditherMagnitude', 'Anti-Banding Dither', 'Shadow gradient smoothing', 0.0, 0.25, 0.01, v => v.toFixed(2), false],
      ['slantDegrees', 'Slant Angle (°)', 'Diagonal rain tilt', -45, 45, 0.5, v => v.toFixed(1) + '°', false],
      ['forwardSpeed', '3D Forward Speed', 'Volumetric camera velocity', 0.0, 1.2, 0.02, v => v.toFixed(2), false],
      ['masterOpacity', 'Master Opacity', 'Global output dimming', 0.1, 1.0, 0.02, v => Math.round(v * 100) + '%', false]
    ];
    const WIZ_STEPS = [
      ['1 · Pace', 'STEP 1 OF 7 · PACING & ENERGY', 'How calm or intense should the rain feel?', 'Watch each rhythm cycle live on the left, or click any card to lock it in.', 'pacing', 'pacingId'],
      ['2 · World', 'STEP 2 OF 7 · FILM & ANIMATRIX WORLD', 'Choose your Matrix visual era', 'Auto-rotates through all 16 Matrix, Animatrix, 3D volumetric, and lore worlds.', 'presets', 'presetId'],
      ['3 · Scale', 'STEP 3 OF 7 · GLYPH SCALE, DENSITY & GLOW', 'Dial in character size and CRT phosphor halo', 'Calibrated automatically for your display DPI.', 'scaleGlow', 'scaleGlowId'],
      ['4 · Color', 'STEP 4 OF 7 · COLOR SIGNATURE', 'Keep authentic film grading or tint the cipher', 'Preview custom CRT phosphor hues live.', 'colors', 'colorId'],
      ['5 · OLED', 'STEP 5 OF 7 · OLED PROTECTION & POWER', 'Protect your panels and tune GPU efficiency', 'Hardware-probed per display via EDID/DisplayID.', 'oledPower', 'oledPowerId'],
      ['6 · Audio', 'STEP 6 OF 7 · LOCAL AUDIO, LIBRARY TAGS & BEAT-SYNC', 'Keep it silent or pair 100% local music to each mode', 'Off by default, primary monitor only, stops immediately when screens sleep.', 'audio', 'audioChoiceId'],
      ['7 · Finish', 'STEP 7 OF 7 · READY TO LAUNCH', 'Review your custom MatrixCalmonical profile', 'Test fullscreen across all monitors or save & finish.', null, null]
    ];

    let S = null, cfg = null, wiz = null, wizStep = 0, wizRotate = true, wizElapsed = 0;
    let lastStructKey = '', auditionOn = false, previewDebounce = 0;
    const $ = id => document.getElementById(id);
    const frame = $('previewFrame');

    const postMsg = (payload) => { try { frame.contentWindow?.postMessage({ __mcStudioCmd: true, ...payload }, '*'); } catch {} };
    const api = async (path, body) => {
      const r = await fetch(BASE + '/' + path, body !== undefined
        ? { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) }
        : undefined);
      return r.json();
    };

    const buildSlidersDom = () => {
      const box = $('slidersBox');
      box.innerHTML = '';
      for (const [key, title, sub, min, max, step] of SLIDERS) {
        const row = document.createElement('div');
        row.className = 'ctrl-row';
        row.innerHTML = `<div><span class="ctrl-label">${title}</span><span class="ctrl-sub">${sub}</span></div>
          <input type="range" id="sl_${key}" min="${min}" max="${max}" step="${step}" />
          <span class="ctrl-val" id="sv_${key}"></span>`;
        box.appendChild(row);
        row.querySelector('input').addEventListener('input', (e) => {
          cfg[key] = parseFloat(e.target.value);
          syncLabels();
          schedulePreview();
        });
      }
    };

    const syncLabels = () => {
      for (const [key, , , , , , fmt] of SLIDERS) {
        const sl = $('sl_' + key), sv = $('sv_' + key);
        if (sl && sv && cfg[key] !== undefined) { sl.value = cfg[key]; sv.textContent = fmt(Number(cfg[key])); }
      }
      $('volSlider').value = cfg.audioVolume; $('volVal').textContent = Math.round(cfg.audioVolume * 100) + '%';
      $('reactSlider').value = cfg.audioReactivityStrength; $('reactVal').textContent = Math.round(cfg.audioReactivityStrength * 100) + '%';
      $('hueSlider').value = cfg.customHueDegrees; $('hueVal').textContent = Math.round(cfg.customHueDegrees) + '°';
      $('satSlider').value = cfg.customSaturation; $('satVal').textContent = Number(cfg.customSaturation).toFixed(2);
      $('blankSlider').value = cfg.blankAfterMinutes; $('blankVal').textContent = cfg.blankAfterMinutes > 0 ? cfg.blankAfterMinutes + 'm' : 'Off';
      $('orbitXSlider').value = cfg.oledOrbitXPx; $('orbitXVal').textContent = '±' + cfg.oledOrbitXPx + 'px';
      $('orbitYSlider').value = cfg.oledOrbitYPx; $('orbitYVal').textContent = '±' + cfg.oledOrbitYPx + 'px';
    };

    const getEditSlot = () => {
      if (cfg.lockGlobalMusicSelection) {
        cfg.globalMusicOverride = cfg.globalMusicOverride || { filterKind: 'AutoSoundtrackMatch', filterValue: '', catalogEntryId: 'auto', cc0StemId: 'auto', localPathOverride: '' };
        return cfg.globalMusicOverride;
      }
      const k = (cfg.preset || 'operator').toLowerCase();
      cfg.presetMusicOverrides = cfg.presetMusicOverrides || {};
      cfg.presetMusicOverrides[k] = cfg.presetMusicOverrides[k] || { filterKind: 'AutoSoundtrackMatch', filterValue: '', catalogEntryId: 'auto', cc0StemId: 'auto', localPathOverride: '' };
      return cfg.presetMusicOverrides[k];
    };

    const syncControlsFromConfig = () => {
      $('modeCalmCard').classList.toggle('active', cfg.behaviorMode === 'Calm');
      $('modeCanonCard').classList.toggle('active', cfg.behaviorMode === 'Canonical');
      $('presetSel').value = cfg.preset;
      $('fontSel').value = cfg.fontOverride || '';
      $('rendererSel').value = cfg.renderer || 'regl';
      $('audioModeSel').value = cfg.audioMode || 'Off';
      $('localLibPanel').classList.toggle('hidden', cfg.audioMode !== 'LocalMusicLibrary');
      $('cc0SubPanel').classList.toggle('hidden', cfg.audioMode !== 'BundledCc0Stems');
      $('lockGlobalMusicChk').checked = !!cfg.lockGlobalMusicSelection;
      $('localPathInput').value = cfg.localAudioPath || '';
      $('shuffleLocalChk').checked = cfg.shuffleLocalAudio !== false;
      $('respectAudioChk').checked = cfg.respectExistingAudio !== false;
      $('beatSyncChk').checked = !!cfg.audioReactiveRain;
      $('hudChk').checked = !!cfg.showNowPlayingHud;
      $('glyphFlipChk').checked = !!cfg.glyphFlip;
      $('customColorChk').checked = !!cfg.useCustomColor;
      $('powerModeSel').value = cfg.powerMode || 'Auto';

      const k = (cfg.preset || 'operator').toLowerCase();
      const ov = cfg.lockGlobalMusicSelection ? cfg.globalMusicOverride : (cfg.presetMusicOverrides || {})[k];
      const fk = (ov && ov.filterKind) || 'AutoSoundtrackMatch';
      $('modeFilterKindSel').value = fk;
      $('modeCatalogSel').value = (ov && ov.catalogEntryId) || 'auto';
      $('modeCc0Sel').value = (ov && ov.cc0StemId) || 'auto';
      $('modeCatalogSel').classList.toggle('hidden', fk !== 'AutoSoundtrackMatch');
      $('modeFacetSel').classList.toggle('hidden', !['Album', 'Artist', 'Genre'].includes(fk));
      $('modeCustomPathInput').classList.toggle('hidden', fk !== 'PlaylistOrPath');
      if (['Album', 'Artist', 'Genre'].includes(fk) && S && S.library) {
        const list = fk === 'Album' ? S.library.albums : fk === 'Artist' ? S.library.artists : S.library.genres;
        const sel = $('modeFacetSel');
        sel.innerHTML = (list || []).map(x => `<option value="${x.value.replace(/"/g, '&quot;')}">${x.displayLabel}</option>`).join('');
        if (ov && ov.filterValue) sel.value = ov.filterValue;
      } else if (fk === 'PlaylistOrPath') {
        $('modeCustomPathInput').value = (ov && (ov.localPathOverride || ov.filterValue)) || '';
      }
      syncLabels();
    };

    const applyPreviewResponse = (p) => {
      $('previewStatus').textContent = p.previewStatus;
      const rm = p.resolvedMusic;
      $('modeMusicHdr').textContent = `ACTIVE MODE MUSIC · ${rm.preset.toUpperCase()} [${cfg.lockGlobalMusicSelection ? 'GLOBAL LOCK' : (rm.isOverridden ? 'CUSTOM OVERRIDE' : 'DEFAULT MODE PAIRING')}]`;
      $('modeMusicResolved').textContent = `Target Profile: ${rm.officialTitle} · Built-In CC0: ${rm.cc0DisplayName}` + (rm.matchSummary ? ` · ${rm.matchSummary}` : '');

      const ml = $('monitorsList');
      ml.innerHTML = '';
      for (const d of p.displays) {
        const div = document.createElement('div');
        div.className = 'mon-item';
        div.innerHTML = `<div><div style="font-weight:600;font-size:12px">${d.titleLine}</div>
          <div style="font-size:11px;color:var(--muted)">${d.telemetryLine}</div>
          <div style="font-size:11px;color:var(--accent)">${d.protectionLine}</div></div>
          <select data-mk="${d.monitorKey}">
            <option value="Auto" ${d.overrideMode === 'Auto' ? 'selected' : ''}>Auto (Hardware)</option>
            <option value="ForceOLED" ${d.overrideMode === 'ForceOLED' ? 'selected' : ''}>Force OLED</option>
            <option value="ForceLCD" ${d.overrideMode === 'ForceLCD' ? 'selected' : ''}>Force IPS-VA</option>
          </select>`;
        div.querySelector('select').addEventListener('change', (ev) => {
          cfg.monitorOverrides = cfg.monitorOverrides || {};
          if (ev.target.value === 'Auto') delete cfg.monitorOverrides[d.monitorKey];
          else cfg.monitorOverrides[d.monitorKey] = ev.target.value;
          schedulePreview(true);
        });
        ml.appendChild(div);
      }

      if (!frame.src) {
        lastStructKey = p.structuralKey;
        frame.src = p.previewUrl;
      } else if (p.structuralKey !== lastStructKey) {
        lastStructKey = p.structuralKey;
        postMsg({ cmd: 'hotSwap', queryString: p.queryString, liveUniforms: p.liveUniforms, liveProtection: p.liveProtection });
      } else {
        postMsg({ cmd: 'live', queryString: p.queryString, liveUniforms: p.liveUniforms, liveProtection: p.liveProtection });
      }
      S.preview = p;
      syncAudition(p);
    };

    const syncAudition = (p) => {
      const rm = p.resolvedMusic;
      $('auditionBtn').textContent = auditionOn ? '🔊 Audition: ON' : '🔇 Audition: OFF';
      if (cfg.showNowPlayingHud) {
        const line = cfg.audioMode === 'LocalMusicLibrary' && rm.firstTrackHud ? rm.firstTrackHud
          : cfg.audioMode === 'BundledCc0Stems' ? `> CC0 SUITE // ${rm.cc0DisplayName}`
          : cfg.audioMode === 'ProceduralSynth' ? `> SYNTH // MATRIX MAINFRAME (${rm.preset.toUpperCase()})`
          : `> LOCAL PROFILE // ${rm.officialTitle}`;
        postMsg({ cmd: 'hud', hud: { visible: true, text: line } });
      } else {
        postMsg({ cmd: 'hud', hud: { visible: false, text: '' } });
      }
      if (!auditionOn) {
        postMsg({ cmd: 'audio', audioOpts: { enabled: false, mode: 'off' } });
        return;
      }
      const mode = cfg.audioMode === 'LocalMusicLibrary' && rm.firstTrackUrl ? 'local'
        : cfg.audioMode === 'ProceduralSynth' ? 'procedural' : 'cc0';
      postMsg({
        cmd: 'audio',
        audioOpts: {
          enabled: true, mode, preset: rm.preset, stemUrl: rm.cc0Url, trackUrl: rm.firstTrackUrl,
          volume: cfg.audioVolume, beatReactive: cfg.audioReactiveRain,
          reactivityStrength: cfg.audioReactivityStrength, maxBloom: p.maxAllowedBloom
        }
      });
    };

    const schedulePreview = (immediate = false) => {
      clearTimeout(previewDebounce);
      previewDebounce = setTimeout(async () => {
        const p = await api('api/preview', { config: cfg, simulateOled: $('simOledChk').checked });
        applyPreviewResponse(p);
      }, immediate ? 5 : 45);
    };

    const setSurface = (name) => {
      $('welcomePanel').classList.toggle('hidden', name !== 'welcome');
      $('wizardPanel').classList.toggle('hidden', name !== 'wizard');
      $('manualPanel').classList.toggle('hidden', name !== 'manual');
      $('demoBanner').classList.toggle('hidden', name !== 'wizard');
      if (name === 'wizard') renderWizard();
    };

    const applyPresetDefaultsClient = async (presetName) => {
      cfg.preset = presetName;
      // Apply preset defaults cleanly via wizard-apply or server preview after syncing
      const tmpWiz = {
        pacingId: cfg.behaviorMode === 'Canonical' ? 'canonical_film' : 'calm_default',
        presetId: presetName, scaleGlowId: 'calibrated_default',
        colorId: cfg.useCustomColor ? 'phosphor_1999' : 'preset_authentic',
        fontOverride: cfg.fontOverride || '', oledPowerId: 'auto_smart',
        blankMinutes: cfg.blankAfterMinutes || 0,
        audioChoiceId: cfg.audioMode === 'LocalMusicLibrary' ? 'local_library' : cfg.audioMode === 'BundledCc0Stems' ? 'cc0_suite' : cfg.audioMode === 'ProceduralSynth' ? 'procedural_synth' : 'silent_off',
        audioReactiveRain: cfg.audioReactiveRain, showNowPlayingHud: cfg.showNowPlayingHud
      };
      const res = await api('api/wizard-apply', tmpWiz);
      cfg = res.config;
      syncControlsFromConfig();
      applyPreviewResponse(res.preview);
    };

    const renderWizard = async () => {
      const tabs = $('wizTabs');
      tabs.innerHTML = '';
      WIZ_STEPS.forEach((st, idx) => {
        const b = document.createElement('button');
        b.className = 'btn' + (idx === wizStep ? ' btn-outline' : '');
        b.style.padding = '3px 7px'; b.style.fontSize = '11px';
        b.textContent = st[0];
        b.onclick = () => { wizStep = idx; wizElapsed = 0; renderWizard(); };
        tabs.appendChild(b);
      });
      const [, tag, title, sub, listKey, field] = WIZ_STEPS[wizStep];
      $('wizStepTag').textContent = tag;
      $('wizStepTitle').textContent = title;
      $('wizStepSub').textContent = sub;
      $('wizPrevStep').disabled = wizStep === 0;
      $('wizNextStep').classList.toggle('hidden', wizStep === 6);
      $('wizFinishBtn').classList.toggle('hidden', wizStep !== 6);
      $('wizAudioExtras').classList.toggle('hidden', wizStep !== 5);
      $('wizSummaryBox').classList.toggle('hidden', wizStep !== 6);
      $('wizRotateToggle').textContent = wizRotate ? '⟳ Auto-Rotate Demo: ON' : '▶ Resume Auto-Rotate';

      const cardsBox = $('wizCards');
      cardsBox.innerHTML = '';
      if (listKey) {
        for (const item of S.wizard[listKey]) {
          const c = document.createElement('div');
          c.className = 'wiz-card' + (wiz[field] === item.id ? ' active' : '');
          c.innerHTML = `<div><div class="wiz-title">${item.title}</div><div class="wiz-sub">${item.subtitle}</div></div>` +
            (item.badge ? `<span class="badge">${item.badge}</span>` : '');
          c.onclick = () => { wiz[field] = item.id; wizRotate = false; applyWizToServer(); };
          cardsBox.appendChild(c);
        }
      }
      await applyWizToServer();
    };

    const applyWizToServer = async () => {
      const res = await api('api/wizard-apply', wiz);
      cfg = res.config;
      $('simOledChk').checked = res.simulateOled;
      $('demoTitle').textContent = `${cfg.behaviorMode} · ${cfg.preset}`;
      if (wizStep === 6) {
        $('wizSummaryBox').innerHTML = res.summaryRows.map(r =>
          `<div style="display:flex;justify-content:space-between;padding:4px 0;border-bottom:1px solid #1E3328"><span style="color:var(--muted)">${r.label}</span><span style="font-weight:600">${r.value}</span></div>`
        ).join('');
      }
      syncControlsFromConfig();
      applyPreviewResponse(res.preview);
    };

    setInterval(() => {
      if ($('wizardPanel').classList.contains('hidden') || !wizRotate || wizStep >= 6 || !S) return;
      wizElapsed += 90;
      $('demoBar').style.width = Math.min(100, (wizElapsed / 3600) * 100).toFixed(1) + '%';
      if (wizElapsed >= 3600) {
        wizElapsed = 0;
        const [, , , , listKey, field] = WIZ_STEPS[wizStep];
        const arr = S.wizard[listKey];
        if (arr && arr.length > 0) {
          const idx = arr.findIndex(x => x.id === wiz[field]);
          wiz[field] = arr[(idx + 1) % arr.length].id;
          renderWizard();
        }
      }
    }, 90);

    window.addEventListener('DOMContentLoaded', async () => {
      buildSlidersDom();
      S = await api('api/state');
      cfg = S.config;
      wiz = S.wizard.initialState;

      $('verBadge').textContent = S.versionBadge;
      $('buildStamp').textContent = S.buildStamp;
      $('platformHint').textContent = `${S.platform} · Live GPU preview`;
      $('footerPath').textContent = `Zero-daemon standalone · Config: ${S.configPath}`;
      if (S.isMobile) {
        $('installBtn').classList.add('hidden');
        $('testFsBtn').textContent = '▶ Fullscreen Rain';
        $('cancelBtn').textContent = 'Back to Rain';
        $('saveCloseBtn').textContent = 'Save & Fullscreen';
      } else {
        $('installBtn').textContent = S.installed ? 'Installed ✓' : 'Install App / CLI';
      }
      if (S.suggestedMusicPath) {
        $('localPathInput').placeholder = S.suggestedMusicPath;
        $('wizMusicPath').placeholder = S.suggestedMusicPath;
      }
      if (S.canPickDeviceFolder) {
        $('pickDeviceMusicBtn').classList.remove('hidden');
        $('wizPickDeviceBtn').classList.remove('hidden');
      }
      if (S.canImportAudioFiles) {
        $('importAudioFilesBtn').classList.remove('hidden');
        $('wizImportFilesBtn').classList.remove('hidden');
      }

      const runMobileMusicPick = async (mode) => {
        $('localIndexStatus').textContent = mode === 'device-folder'
          ? 'Checking device audio permission & scanning Music folder...'
          : 'Opening system audio file picker...';
        const res = await api('api/mobile-pick-music', { mode });
        if (!res.ok) {
          $('localIndexStatus').textContent = res.message || 'Music selection cancelled.';
          return;
        }
        cfg.localAudioPath = res.selectedPath;
        cfg.audioMode = 'LocalMusicLibrary';
        wiz.audioChoiceId = 'local_library';
        $('localPathInput').value = res.selectedPath;
        $('wizMusicPath').value = res.selectedPath;
        S.library = res.library;
        $('localIndexStatus').textContent = (res.message ? res.message + ' · ' : '') + res.library.statusLine;
        syncControlsFromConfig();
        applyPreviewResponse(res.preview);
      };
      $('pickDeviceMusicBtn').onclick = $('wizPickDeviceBtn').onclick = () => runMobileMusicPick('device-folder');
      $('importAudioFilesBtn').onclick = $('wizImportFilesBtn').onclick = () => runMobileMusicPick('import-files');
      $('simOledChk').checked = S.simulateOled;
      $('localIndexStatus').textContent = S.library.statusLine;
      $('creditsPre').textContent = S.credits;

      $('presetSel').innerHTML = S.presets.map(p => `<option value="${p.id}">${p.title} (${p.id})</option>`).join('');
      $('fontSel').innerHTML = S.fonts.map(f => `<option value="${f}">${f || 'Preset Default'}</option>`).join('');
      $('modeCatalogSel').innerHTML = `<option value="auto">Auto — Mode's Default Matrix / Animatrix Tag Profile</option>` +
        S.catalogEntries.map(e => `<option value="${e.id}">${e.title}</option>`).join('');
      $('modeCc0Sel').innerHTML = `<option value="auto">Auto — Mode's Default CC0 Stem</option>` +
        S.cc0Stems.map(s => `<option value="${s.id}">${s.displayName}</option>`).join('');

      syncControlsFromConfig();
      applyPreviewResponse(S.preview);

      if (FORCE_WIZ) setSurface('wizard');
      else if (!cfg.firstRunCompleted) setSurface('welcome');
      else setSurface('manual');

      $('welStartWiz').onclick = () => { wizRotate = true; wizStep = 0; setSurface('wizard'); };
      $('welDefaults').onclick = async () => { cfg.firstRunCompleted = true; await api('api/save', { config: cfg, close: false }); setSurface('manual'); };
      $('welManual').onclick = () => { cfg.firstRunCompleted = true; setSurface('manual'); };
      $('openWizBtn').onclick = $('manualWizBtn').onclick = () => { wizRotate = true; wizStep = 0; setSurface('wizard'); };
      $('wizToManualBtn').onclick = () => setSurface('manual');
      $('wizDefaultsBtn').onclick = () => { location.reload(); };
      $('wizRotateToggle').onclick = () => { wizRotate = !wizRotate; renderWizard(); };
      $('wizPrevOpt').onclick = () => { wizRotate = false; const [, , , , lk, fd] = WIZ_STEPS[wizStep]; if (lk) { const a = S.wizard[lk]; const i = a.findIndex(x => x.id === wiz[fd]); wiz[fd] = a[(i - 1 + a.length) % a.length].id; renderWizard(); } };
      $('wizNextOpt').onclick = () => { wizRotate = false; const [, , , , lk, fd] = WIZ_STEPS[wizStep]; if (lk) { const a = S.wizard[lk]; const i = a.findIndex(x => x.id === wiz[fd]); wiz[fd] = a[(i + 1) % a.length].id; renderWizard(); } };
      $('wizPrevStep').onclick = () => { if (wizStep > 0) { wizStep--; renderWizard(); } };
      $('wizNextStep').onclick = () => { if (wizStep < 6) { wizStep++; renderWizard(); } };
      $('wizFinishBtn').onclick = () => api('api/save', { config: cfg, close: true });
      $('wizBeatChk').onchange = (e) => { wiz.audioReactiveRain = e.target.checked; applyWizToServer(); };
      $('wizHudChk').onchange = (e) => { wiz.showNowPlayingHud = e.target.checked; applyWizToServer(); };
      $('wizScanBtn').onclick = async () => { const lib = await api('api/scan-library', { path: $('wizMusicPath').value }); S.library = lib; $('localIndexStatus').textContent = lib.statusLine; schedulePreview(true); };

      $('modeCalmCard').onclick = () => { cfg.behaviorMode = 'Calm'; applyPresetDefaultsClient(cfg.preset); };
      $('modeCanonCard').onclick = () => { cfg.behaviorMode = 'Canonical'; applyPresetDefaultsClient(cfg.preset); };
      $('presetSel').onchange = (e) => applyPresetDefaultsClient(e.target.value);
      $('fontSel').onchange = (e) => { cfg.fontOverride = e.target.value; schedulePreview(true); };
      $('rendererSel').onchange = (e) => { cfg.renderer = e.target.value; schedulePreview(true); };
      $('audioModeSel').onchange = (e) => { cfg.audioMode = e.target.value; syncControlsFromConfig(); schedulePreview(true); };
      $('lockGlobalMusicChk').onchange = (e) => { cfg.lockGlobalMusicSelection = e.target.checked; syncControlsFromConfig(); schedulePreview(true); };
      $('resetModeMusicBtn').onclick = () => {
        if (cfg.lockGlobalMusicSelection) { cfg.lockGlobalMusicSelection = false; cfg.globalMusicOverride = null; }
        else if (cfg.presetMusicOverrides) delete cfg.presetMusicOverrides[(cfg.preset || 'operator').toLowerCase()];
        syncControlsFromConfig(); schedulePreview(true);
      };
      $('scanLibBtn').onclick = async () => {
        cfg.localAudioPath = $('localPathInput').value.trim();
        const lib = await api('api/scan-library', { path: cfg.localAudioPath });
        S.library = lib; $('localIndexStatus').textContent = lib.statusLine;
        syncControlsFromConfig(); schedulePreview(true);
      };
      $('localPathInput').onchange = () => $('scanLibBtn').click();
      $('modeFilterKindSel').onchange = (e) => {
        const slot = getEditSlot(); slot.filterKind = e.target.value; slot.filterValue = '';
        syncControlsFromConfig();
        if (['Album', 'Artist', 'Genre'].includes(slot.filterKind) && $('modeFacetSel').value) slot.filterValue = $('modeFacetSel').value;
        schedulePreview(true);
      };
      $('modeCatalogSel').onchange = (e) => { getEditSlot().catalogEntryId = e.target.value; schedulePreview(true); };
      $('modeFacetSel').onchange = (e) => { getEditSlot().filterValue = e.target.value; schedulePreview(true); };
      $('modeCustomPathInput').onchange = (e) => { const s = getEditSlot(); s.filterValue = e.target.value.trim(); s.localPathOverride = s.filterValue; schedulePreview(true); };
      $('modeCc0Sel').onchange = (e) => { getEditSlot().cc0StemId = e.target.value; schedulePreview(true); };
      $('shuffleLocalChk').onchange = (e) => { cfg.shuffleLocalAudio = e.target.checked; schedulePreview(true); };

      $('volSlider').oninput = (e) => { cfg.audioVolume = parseFloat(e.target.value); syncLabels(); postMsg({ cmd: 'volume', volume: cfg.audioVolume }); };
      $('reactSlider').oninput = (e) => { cfg.audioReactivityStrength = parseFloat(e.target.value); syncLabels(); schedulePreview(); };
      $('respectAudioChk').onchange = (e) => { cfg.respectExistingAudio = e.target.checked; };
      $('beatSyncChk').onchange = (e) => { cfg.audioReactiveRain = e.target.checked; schedulePreview(true); };
      $('hudChk').onchange = (e) => { cfg.showNowPlayingHud = e.target.checked; schedulePreview(true); };
      $('glyphFlipChk').onchange = (e) => { cfg.glyphFlip = e.target.checked; schedulePreview(); };
      $('customColorChk').onchange = (e) => { cfg.useCustomColor = e.target.checked; schedulePreview(true); };
      $('hueSlider').oninput = (e) => { cfg.customHueDegrees = parseFloat(e.target.value); cfg.useCustomColor = true; $('customColorChk').checked = true; syncLabels(); schedulePreview(); };
      $('satSlider').oninput = (e) => { cfg.customSaturation = parseFloat(e.target.value); cfg.useCustomColor = true; $('customColorChk').checked = true; syncLabels(); schedulePreview(); };
      document.querySelectorAll('.swatch').forEach(b => b.onclick = () => {
        cfg.useCustomColor = true; cfg.customHueDegrees = parseFloat(b.dataset.h); cfg.customSaturation = parseFloat(b.dataset.s);
        syncControlsFromConfig(); schedulePreview(true);
      });
      $('powerModeSel').onchange = (e) => { cfg.powerMode = e.target.value; schedulePreview(true); };
      $('blankSlider').oninput = (e) => { cfg.blankAfterMinutes = parseInt(e.target.value, 10); syncLabels(); };
      $('orbitXSlider').oninput = (e) => { cfg.oledOrbitXPx = parseInt(e.target.value, 10); syncLabels(); schedulePreview(); };
      $('orbitYSlider').oninput = (e) => { cfg.oledOrbitYPx = parseInt(e.target.value, 10); syncLabels(); schedulePreview(); };
      $('simOledChk').onchange = () => schedulePreview(true);

      $('auditionBtn').onclick = () => { auditionOn = !auditionOn; syncAudition(S.preview); };
      $('testFsBtn').onclick = () => api('api/test-fullscreen', {});
      $('installBtn').onclick = async () => { const r = await api('api/install', {}); $('installBtn').textContent = r.installed ? 'Installed ✓' : 'Install App / CLI'; alert(r.message); };
      $('creditsBtn').onclick = () => $('creditsModal').classList.remove('hidden');
      $('closeCreditsBtn').onclick = () => $('creditsModal').classList.add('hidden');
      $('resetAllBtn').onclick = async () => {
        wiz = { pacingId: 'calm_default', presetId: 'operator', scaleGlowId: 'calibrated_default', colorId: 'preset_authentic', fontOverride: '', oledPowerId: 'auto_smart', blankMinutes: 0, audioChoiceId: 'silent_off', audioReactiveRain: false, showNowPlayingHud: false };
        await applyWizToServer();
      };
      $('cancelBtn').onclick = () => api('api/close', {});
      $('saveCloseBtn').onclick = () => api('api/save', { config: cfg, close: true });
    });
  })();
  </script>
</body>
</html>
""";
}
