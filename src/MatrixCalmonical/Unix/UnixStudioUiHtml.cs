namespace MatrixCalmonical;

/// <summary>
/// Full dark-emerald two-column MatrixCalmonical Settings Studio, First-Launch Welcome Chooser, and 7-Step Auto-Rotating
/// Demo &amp; Setup Wizard UI for Linux (WebKit2GTK / Chromium), macOS (AppKit WKWebView), Android, and iOS.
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
    .btn:hover, .btn:focus-visible, .mode-card:focus-visible, .wiz-card:focus-visible { border-color: var(--accent); outline: none; }
    .btn-primary { background: var(--accent-dim); color: #04140B; border-color: var(--accent); font-weight: 700; }
    .btn-outline { background: #143322; color: #7CFFB9; border-color: var(--accent); font-weight: 600; }
    .btn-pill { padding: 3px 9px; font-size: 11px; }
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
    .footer { display: flex; justify-content: space-between; align-items: center; padding-top: 6px; border-top: 1px solid #1B2921; gap: 8px; }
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
      .btn-pill { padding: 5px 10px; font-size: 12px; }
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
            <span id="verBadge" class="badge">v1.8.0</span>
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
              <span id="demoBadge" style="font-size:10px;font-weight:700;color:var(--accent)">⟳ LIVE DEMO ROTATION</span>
              <span id="demoStepHint" style="font-size:10px;color:#9BC2AC">Auto-cycling (3.6s)</span>
            </div>
            <div id="demoTitle" style="font-weight:600;font-size:12px;margin-top:2px">Calm Ambient · Operator</div>
            <div class="progress-track"><div id="demoBar" class="progress-fill"></div></div>
          </div>

          <div id="previewStatus" class="sub-hint" style="margin-bottom:6px">Initializing GPU Preview...</div>
          <label class="chk-row">
            <input type="checkbox" id="simOledChk" aria-label="Simulate OLED Protection in Preview" />
            <span>Simulate OLED Protection in Preview (2D orbit / 3D drift &amp; nit caps)</span>
          </label>
          <div class="btn-row" style="margin-top:8px">
            <button class="btn btn-primary" id="testFsBtn" title="Test Fullscreen (F5 or Ctrl+T)">Test Fullscreen (/s)</button>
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
          <div class="wiz-card active" id="welStartWiz" tabindex="0" role="button" style="margin-top:14px">
            <div>
              <div class="wiz-title" style="color:var(--accent);font-size:14px">✦ Launch Interactive Demo &amp; 7-Step Setup Wizard</div>
              <div class="wiz-sub">Rotates live previews of pacing, all 16 Matrix &amp; Animatrix worlds, glyph scale, phosphor hues, OLED care, and 100% local tag-indexed audio.</div>
            </div>
            <span class="badge">RECOMMENDED</span>
          </div>
          <div class="wiz-card" id="welDefaults" tabindex="0" role="button">
            <div>
              <div class="wiz-title">✓ Use Recommended Defaults (Calm Ambient Operator)</div>
              <div class="wiz-sub">Applies peaceful Calm Ambient 1999 Operator defaults with automatic per-monitor OLED burn-in protection.</div>
            </div>
          </div>
          <div class="wiz-card" id="welManual" tabindex="0" role="button">
            <div>
              <div class="wiz-title">⚙ Go Full Manual (Advanced Settings Studio)</div>
              <div class="wiz-sub">Jump straight to all 15 shader sliders, 1:1 Canonical toggle, HSL color controls, and per-mode local music library pairing.</div>
            </div>
          </div>
        </div>

        <!-- 2. Interactive 7-Step Auto-Rotating Demo Wizard -->
        <div id="wizardPanel" class="card hidden">
          <div class="brand-row" style="margin-bottom:10px;flex-wrap:wrap;gap:6px">
            <div class="btn-row" id="wizTabs" role="tablist" aria-label="Setup Wizard Steps"></div>
            <div class="btn-row">
              <button class="btn" id="wizDefaultsBtn" title="Apply recommended Calm Operator defaults and exit wizard">Use Full Defaults</button>
              <button class="btn" id="wizToManualBtn" title="Discard uncommitted wizard rotation and return to Manual Studio (Esc)">Cancel → Full Manual</button>
            </div>
          </div>
          <div id="wizRotateBar" class="banner" style="display:flex;justify-content:space-between;align-items:center;gap:8px">
            <button class="btn btn-outline" id="wizRotateToggle">⟳ Auto-Rotate Demo: ON</button>
            <span id="wizRotateHint" class="sub-hint" style="flex:1">Cycling options live every 3.6s — click any card or use ◀ / ▶ keys to lock it in.</span>
            <div class="btn-row">
              <button class="btn" id="wizPrevOpt" title="Previous option (Left Arrow)">◀ Prev</button>
              <button class="btn" id="wizNextOpt" title="Next option (Right Arrow)">Next ▶</button>
            </div>
          </div>
          <div id="wizStepTag" class="sec-title" style="margin-top:10px">STEP 1 OF 7</div>
          <h3 id="wizStepTitle" style="margin:2px 0 4px;font-size:17px">How calm or intense should the rain feel?</h3>
          <div id="wizStepSub" class="sec-hint"></div>

          <!-- Step 2 Era Quick-Filter Pills -->
          <div id="wizFilterRow" class="btn-row hidden" style="margin-bottom:8px" role="group" aria-label="Filter Matrix eras in Wizard">
            <button class="btn btn-pill btn-outline wiz-era-pill" data-era="All" type="button">All Worlds (16)</button>
            <button class="btn btn-pill wiz-era-pill" data-era="Films" type="button">Matrix Films (5)</button>
            <button class="btn btn-pill wiz-era-pill" data-era="Animatrix" type="button">The Animatrix (3)</button>
            <button class="btn btn-pill wiz-era-pill" data-era="3D" type="button">3D Volumetric (4)</button>
            <button class="btn btn-pill wiz-era-pill" data-era="Variants" type="button">Lore &amp; Variants (5)</button>
          </div>

          <div id="wizCards"></div>

          <!-- Step 4 Optional Typography Mix-and-Match (1:1 Parity with Windows WPF) -->
          <div id="wizTypographyExtras" class="banner hidden">
            <div class="sec-title">Optional Typography Mix-and-Match</div>
            <div class="ctrl-row-2">
              <span class="ctrl-label">Glyph Alphabet Override</span>
              <select id="wizFontSel" aria-label="Wizard Glyph Alphabet Override"></select>
            </div>
            <label class="chk-row" style="margin-bottom:0">
              <input type="checkbox" id="wizMirrorChk" />
              <span>Mirror glyphs horizontally (authentic backwards katakana)</span>
            </label>
          </div>

          <!-- Step 5 Automatic Monitor Sleep Timer (DPMS) Extras (1:1 Parity with Windows WPF) -->
          <div id="wizSleepExtras" class="banner hidden">
            <div class="sec-title">Automatic Monitor Sleep Timer (DPMS)</div>
            <div class="sec-hint" style="margin-bottom:7px">Optionally put displays into hardware standby after running the screensaver for a set time:</div>
            <div class="btn-row" id="wizSleepPills">
              <button class="btn btn-pill btn-outline wiz-sleep-pill" data-mins="0" type="button">Never (Continuous)</button>
              <button class="btn btn-pill wiz-sleep-pill" data-mins="15" type="button">After 15 min</button>
              <button class="btn btn-pill wiz-sleep-pill" data-mins="30" type="button">After 30 min</button>
              <button class="btn btn-pill wiz-sleep-pill" data-mins="60" type="button">After 60 min</button>
            </div>
          </div>

          <!-- Step 6 Audio & Beat-Reactivity Extras -->
          <div id="wizAudioExtras" class="banner hidden">
            <div class="brand-row" style="margin-bottom:6px;flex-wrap:wrap;gap:6px">
              <span class="sec-title" style="margin:0">Local Mode Pairing &amp; Audio-Reactive Rain</span>
              <button class="btn btn-outline btn-pill" id="wizAuditionBtn" type="button">🔊 Audition Sound</button>
            </div>
            <div id="wizMatchedMusicText" style="font-size:11.5px;color:#B5DEC6;margin-bottom:7px"></div>
            <div class="ctrl-row-2">
              <span class="ctrl-label">Local Music Folder / .m3u8</span>
              <div style="display:flex;flex-wrap:wrap;gap:6px">
                <input type="text" id="wizMusicPath" aria-label="Wizard Local Music Folder or Playlist" placeholder="~/Music" style="flex:1;min-width:160px" />
                <button class="btn" id="wizScanBtn" type="button">⟳ Scan</button>
                <button class="btn btn-outline hidden" id="wizPickDeviceBtn" type="button">📁 Device Music</button>
                <button class="btn btn-outline hidden" id="wizImportFilesBtn" type="button">🎵 Import Tracks</button>
              </div>
            </div>
            <label class="chk-row"><input type="checkbox" id="wizBeatChk" /><span>Audio-Reactive Rain (Web Audio 3-band FFT pulses ripples &amp; glow)</span></label>
            <label class="chk-row" style="margin-bottom:0"><input type="checkbox" id="wizHudChk" /><span>Show OLED-orbiting CRT 'NOW PLAYING' terminal ticker on primary display</span></label>
          </div>

          <!-- Step 7 Summary & Quick Launch Actions -->
          <div id="wizSummaryBox" class="banner hidden"></div>
          <div id="wizFinishActions" class="btn-row hidden" style="margin-top:8px">
            <button class="btn btn-outline" id="wizTestFsBtn" type="button">Test Fullscreen (/s)</button>
            <button class="btn" id="wizKeepManualBtn" type="button">Keep Choices &amp; Open Full Manual Sliders</button>
          </div>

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
              <div class="mode-card active" id="modeCalmCard" tabindex="0" role="radio" aria-checked="true">
                <div class="wiz-title">Calm Ambient (Default)</div>
                <div class="wiz-sub">Relaxed speed, spacious density &amp; soft non-flashing waves</div>
              </div>
              <div class="mode-card" id="modeCanonCard" tabindex="0" role="radio" aria-checked="false">
                <div class="wiz-title">1:1 Canonical (Rezmason)</div>
                <div class="wiz-sub">Authentic upstream film speed, dense streams &amp; crisp bloom</div>
              </div>
            </div>
            <div class="btn-row" id="manualPresetFilters" style="margin-bottom:6px" role="group" aria-label="Filter presets by era">
              <button class="btn btn-pill btn-outline manual-era-pill" data-era="All" type="button">All (16)</button>
              <button class="btn btn-pill manual-era-pill" data-era="Films" type="button">Films (5)</button>
              <button class="btn btn-pill manual-era-pill" data-era="Animatrix" type="button">Animatrix (3)</button>
              <button class="btn btn-pill manual-era-pill" data-era="3D" type="button">3D (4)</button>
              <button class="btn btn-pill manual-era-pill" data-era="Variants" type="button">Lore &amp; Variants (5)</button>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">Matrix / Animatrix Preset</span><span class="ctrl-sub">16 film, Animatrix, 3D &amp; lore modes</span></div>
              <select id="presetSel" aria-label="Matrix and Animatrix Preset"></select>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">Glyph Font Override</span><span class="ctrl-sub">Swap character alphabet</span></div>
              <select id="fontSel" aria-label="Glyph Font Override"></select>
            </div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">GPU Shader Backend</span><span class="ctrl-sub">WebGL2 (regl) or WebGPU</span></div>
              <select id="rendererSel" aria-label="GPU Shader Backend">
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
              <select id="audioModeSel" aria-label="Local Audio Engine">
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
                  <input type="text" id="localPathInput" aria-label="Local Music Root or Playlist Path" placeholder="~/Music or /path/to/playlist.m3u8" style="flex:1;min-width:170px" />
                  <button class="btn" id="scanLibBtn" type="button">⟳ Scan</button>
                  <button class="btn btn-outline hidden" id="pickDeviceMusicBtn" type="button">📁 Device Music</button>
                  <button class="btn btn-outline hidden" id="importAudioFilesBtn" type="button">🎵 Import Tracks</button>
                </div>
              </div>
              <div id="localIndexStatus" class="banner" style="background:#101D16;color:#9CE6BE;font-size:11px"></div>
              <div class="ctrl-row-2">
                <div><span class="ctrl-label">Mode Library Rule</span><span class="ctrl-sub">Per-mode tag matching or override</span></div>
                <select id="modeFilterKindSel" aria-label="Mode Library Rule">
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
                  <select id="modeCatalogSel" aria-label="Soundtrack Tag Profile"></select>
                  <select id="modeFacetSel" class="hidden" aria-label="Indexed Facet Value"></select>
                  <input type="text" id="modeCustomPathInput" class="hidden" aria-label="Custom Mode Playlist Path" placeholder="/path/to/mode.m3u8" />
                </div>
              </div>
              <label class="chk-row"><input type="checkbox" id="shuffleLocalChk" /><span>Prioritize mode-matched tracks in album/track order, then shuffle remaining tracks</span></label>
            </div>

            <div id="cc0SubPanel" class="hidden">
              <div class="ctrl-row-2">
                <div><span class="ctrl-label">Built-In CC0 Stem for Mode</span><span class="ctrl-sub">Mode-matched 100% offline loop</span></div>
                <select id="modeCc0Sel" aria-label="Built-In CC0 Stem"></select>
              </div>
            </div>

            <div class="ctrl-row">
              <div><span class="ctrl-label">Screensaver Audio Volume</span><span class="ctrl-sub">Volume for Local Library, CC0 &amp; Synth</span></div>
              <input type="range" id="volSlider" aria-label="Screensaver Audio Volume" min="0" max="1" step="0.01" />
              <span class="ctrl-val" id="volVal">55%</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Beat-Reactivity Strength</span><span class="ctrl-sub">Ripple &amp; glow pulse (OLED-capped)</span></div>
              <input type="range" id="reactSlider" aria-label="Beat-Reactivity Strength" min="0.10" max="1" step="0.01" />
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
              <input type="range" id="hueSlider" aria-label="Custom Hue Degrees" min="0" max="360" step="1" />
              <span class="ctrl-val" id="hueVal">120°</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Saturation</span></div>
              <input type="range" id="satSlider" aria-label="Custom Saturation" min="0" max="1" step="0.01" />
              <span class="ctrl-val" id="satVal">0.90</span>
            </div>
            <div class="btn-row" style="margin-top:6px">
              <button class="btn swatch" data-h="140" data-s="0.85" type="button">1999 Phosphor</button>
              <button class="btn swatch" data-h="110" data-s="0.92" type="button">Reloaded Green</button>
              <button class="btn swatch" data-h="42" data-s="0.95" type="button">Amber Gold</button>
              <button class="btn swatch" data-h="0" data-s="0.95" type="button">Red Pill</button>
              <button class="btn swatch" data-h="185" data-s="0.90" type="button">Cyber Cyan</button>
            </div>
          </div>

          <div class="card">
            <div class="sec-title">Power Efficiency &amp; OLED Panel Protection</div>
            <div class="ctrl-row-2">
              <div><span class="ctrl-label">GPU Power Profile</span><span class="ctrl-sub">Auto switches on battery power</span></div>
              <select id="powerModeSel" aria-label="GPU Power Profile">
                <option value="Auto">Auto (AC = 120Hz+ Perf, Battery = Low-Power Efficiency)</option>
                <option value="Performance">High Performance (Native 120Hz–240Hz, 1.0x Resolution)</option>
                <option value="Efficiency">Low-Power Efficiency (45 FPS Cap, 0.60x Resolution)</option>
              </select>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">Blank After (min)</span><span class="ctrl-sub">0 = Continuous</span></div>
              <input type="range" id="blankSlider" aria-label="DPMS Blank After Minutes" min="0" max="240" step="5" />
              <span class="ctrl-val" id="blankVal">Off</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">OLED 2D Orbit X (±px)</span></div>
              <input type="range" id="orbitXSlider" aria-label="OLED 2D Orbit X Pixels" min="0" max="120" step="1" />
              <span class="ctrl-val" id="orbitXVal">±28px</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">OLED 2D Orbit Y (±px)</span></div>
              <input type="range" id="orbitYSlider" aria-label="OLED 2D Orbit Y Pixels" min="0" max="90" step="1" />
              <span class="ctrl-val" id="orbitYVal">±20px</span>
            </div>
            <div class="ctrl-row">
              <div><span class="ctrl-label">OLED 2D Orbit Period (s)</span><span class="ctrl-sub">Seconds per Lissajous cycle</span></div>
              <input type="range" id="orbitPeriodSlider" aria-label="OLED 2D Orbit Period Seconds" min="30" max="900" step="10" />
              <span class="ctrl-val" id="orbitPeriodVal">180s</span>
            </div>
          </div>
        </div>
      </div>
    </div>

    <div class="footer">
      <span id="footerPath" class="sub-hint">Zero-daemon standalone · 100% local &amp; offline · Shortcuts: Ctrl+S Save · F5 Test · Esc Close</span>
      <div class="btn-row">
        <input type="file" id="importProfileInput" class="hidden" accept=".json,application/json" />
        <button class="btn" id="importProfileBtn" type="button" title="Import a portable MatrixCalmonical .json profile">Import Profile</button>
        <button class="btn" id="exportProfileBtn" type="button" title="Export a portable zero-PII .json profile">Export Profile</button>
        <button class="btn" id="resetAllBtn" type="button">Reset Defaults</button>
        <button class="btn" id="cancelBtn" type="button" title="Close without saving (Esc)">Close</button>
        <button class="btn btn-primary" id="saveCloseBtn" type="button" title="Save settings and close (Ctrl+S / Cmd+S)">Save &amp; Close</button>
      </div>
    </div>
  </div>

  <div id="creditsModal" class="modal-backdrop hidden" role="dialog" aria-modal="true" aria-labelledby="creditsModalTitle">
    <div class="modal">
      <div class="brand-row" style="margin-bottom:8px">
        <span id="creditsModalTitle" class="sec-title" style="margin:0">Third-Party Open-Source Notices (MIT &amp; CC0 1.0)</span>
        <button class="btn" id="closeCreditsBtn" type="button">Close (Esc)</button>
      </div>
      <pre id="creditsPre"></pre>
    </div>
  </div>

  <script>
  (() => {
    const BASE = '{{baseTokenUrl}}';
    const FORCE_WIZ = {{(forceWizardOnOpen ? "true" : "false")}};
    const SLIDERS = [
      ['symbolSizeDip', 'Glyph Scale (DIP px)', 'Uniform character size across DPIs', 5, 64, 0.5, v => v.toFixed(1) + 'px'],
      ['animationSpeed', 'Master Animation Speed', 'Overall time multiplier', 0.10, 3.0, 0.05, v => v.toFixed(2) + 'x'],
      ['density', 'Stream Density', 'Active column fill ratio', 0.15, 2.5, 0.05, v => v.toFixed(2)],
      ['fallSpeed', 'Raindrop Fall Speed', 'Vertical cascade velocity', 0.005, 3.0, 0.01, v => v.toFixed(2)],
      ['cycleSpeed', 'Glyph Mutation Rate', 'Symbol cycling speed', 0.0005, 0.50, 0.0005, v => v.toFixed(4)],
      ['raindropLength', 'Trail Length', 'Phosphor decay tail length', 0.10, 5.0, 0.05, v => v.toFixed(2)],
      ['bloomSize', 'Phosphor Bloom Radius', 'Halo spread', 0.0, 1.0, 0.02, v => v.toFixed(2)],
      ['bloomStrength', 'Phosphor Bloom Intensity', 'OLED-capped automatically', 0.0, 1.0, 0.02, v => v.toFixed(2)],
      ['rippleSpeed', 'Ripple / Wave Speed', 'Pulse wave speed', 0.0, 1.0, 0.01, v => v.toFixed(2)],
      ['rippleIntensity', 'Ripple / Wave Intensity', 'Pulse brightness', 0.0, 1.0, 0.02, v => v.toFixed(2)],
      ['ditherMagnitude', 'Anti-Banding Dither', 'Shadow gradient smoothing', 0.0, 0.50, 0.01, v => v.toFixed(2)],
      ['slantDegrees', 'Slant Angle (°)', 'Diagonal rain tilt', -90, 90, 0.5, v => v.toFixed(1) + '°'],
      ['forwardSpeed', '3D Forward Speed', 'Volumetric camera velocity', 0.0, 2.0, 0.02, v => v.toFixed(2)],
      ['masterOpacity', 'Master Opacity', 'Global output dimming', 0.05, 1.0, 0.02, v => Math.round(v * 100) + '%']
    ];
    const WIZ_STEPS = [
      ['1 · Pace', 'STEP 1 OF 7 · PACING & ENERGY', 'How calm or intense should the rain feel?', 'Watch each rhythm cycle live on the left, or click any card to lock it in.', 'pacing', 'pacingId'],
      ['2 · World', 'STEP 2 OF 7 · FILM & ANIMATRIX WORLD', 'Choose your Matrix visual era', 'Auto-rotates through all 16 Matrix, Animatrix, 3D volumetric, and lore worlds.', 'presets', 'presetId'],
      ['3 · Scale', 'STEP 3 OF 7 · GLYPH SCALE, DENSITY & GLOW', 'Dial in character size and CRT phosphor halo', 'Calibrated automatically for your display DPI.', 'scaleGlow', 'scaleGlowId'],
      ['4 · Color', 'STEP 4 OF 7 · COLOR SIGNATURE & ALPHABET', 'Keep authentic film grading or tint the cipher', 'Preview custom CRT phosphor hues and optionally swap glyph alphabets or mirror katakana.', 'colors', 'colorId'],
      ['5 · OLED', 'STEP 5 OF 7 · OLED PROTECTION, POWER & SLEEP', 'Protect your panels and tune GPU efficiency', 'Hardware-probed per display via EDID/DisplayID; choose your policy and DPMS sleep timer.', 'oledPower', 'oledPowerId'],
      ['6 · Audio', 'STEP 6 OF 7 · LOCAL AUDIO, LIBRARY TAGS & BEAT-SYNC', 'Keep it silent or pair 100% local music to each mode', 'Off by default, primary monitor only, stops immediately when screens sleep.', 'audio', 'audioChoiceId'],
      ['7 · Finish', 'STEP 7 OF 7 · READY TO LAUNCH', 'Review your custom MatrixCalmonical profile', 'Test fullscreen across all monitors, open manual sliders, or save & finish.', null, null]
    ];
    const FONT_LABELS = {
      '': 'Preset Default (Authentic film glyphs)',
      matrixcode: 'Matrix Code — Classic 1999/2003 kana',
      resurrections: 'Resurrections — 2021 sharp MSDF + glints',
      megacity: 'Mega City — Revolutions skyline symbols',
      coptic: 'Coptic — Ancient Gnostic script',
      gothic: 'Gothic — Sharp medieval runes',
      huberfishA: 'Huberfish A — Angular cipher',
      huberfishD: 'Huberfish D — Rounded alien cipher',
      neomatrixology: 'NeoMatrixology — Minimalist blocks'
    };

    let S = null, cfg = null, wiz = null, wizStep = 0, wizRotate = true, wizElapsed = 0;
    let activeSurface = 'manual', manualEraFilter = 'All', preWizCfg = null, preWizSimOled = false;
    let lastStructKey = '', auditionOn = false, previewDebounce = 0;
    const $ = id => document.getElementById(id);
    const frame = $('previewFrame');

    const matchesEra = (item, era) => {
      if (!era || era === 'All') return true;
      if (era === 'Films') return item.category === 'Films' || item.id === '3d';
      return item.category === era;
    };

    const bindCardKeyActivate = (el, handler) => {
      el.onclick = handler;
      el.onkeydown = (ev) => {
        if (ev.key === 'Enter' || ev.key === ' ') {
          ev.preventDefault();
          handler();
        }
      };
    };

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
          <input type="range" id="sl_${key}" aria-label="${title}" min="${min}" max="${max}" step="${step}" />
          <span class="ctrl-val" id="sv_${key}"></span>`;
        box.appendChild(row);
        row.querySelector('input').addEventListener('input', (e) => {
          cfg[key] = parseFloat(e.target.value);
          syncLabels();
          schedulePreview();
        });
      }
    };

    const populateManualPresetSelect = () => {
      if (!S || !S.presets) return;
      const filtered = S.presets.filter(p => matchesEra(p, manualEraFilter));
      const list = filtered.some(p => p.id === cfg.preset)
        ? filtered
        : [...S.presets.filter(p => p.id === cfg.preset), ...filtered];
      $('presetSel').innerHTML = list.map(p => `<option value="${p.id}">${p.title} (${p.id})</option>`).join('');
      $('presetSel').value = cfg.preset;
      document.querySelectorAll('.manual-era-pill').forEach(b => {
        b.classList.toggle('btn-outline', b.dataset.era === manualEraFilter);
      });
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
      const opSec = cfg.oledOrbitPeriodSec || 180;
      $('orbitPeriodSlider').value = opSec; $('orbitPeriodVal').textContent = opSec + 's';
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
      const isCalm = cfg.behaviorMode === 'Calm';
      $('modeCalmCard').classList.toggle('active', isCalm);
      $('modeCalmCard').setAttribute('aria-checked', isCalm ? 'true' : 'false');
      $('modeCanonCard').classList.toggle('active', !isCalm);
      $('modeCanonCard').setAttribute('aria-checked', !isCalm ? 'true' : 'false');
      populateManualPresetSelect();
      $('fontSel').value = cfg.fontOverride || '';
      $('rendererSel').value = cfg.renderer || 'regl';
      $('audioModeSel').value = cfg.audioMode || 'Off';
      $('localLibPanel').classList.toggle('hidden', cfg.audioMode !== 'LocalMusicLibrary');
      $('cc0SubPanel').classList.toggle('hidden', cfg.audioMode !== 'BundledCc0Stems');
      $('lockGlobalMusicChk').checked = !!cfg.lockGlobalMusicSelection;
      $('localPathInput').value = cfg.localAudioPath || '';
      $('wizMusicPath').value = cfg.localAudioPath || '';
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
      const summaryLine = `Target Profile: ${rm.officialTitle} · Built-In CC0: ${rm.cc0DisplayName}` + (rm.matchSummary ? ` · ${rm.matchSummary}` : '');
      $('modeMusicResolved').textContent = summaryLine;
      $('wizMatchedMusicText').textContent = `Matched for ${rm.preset}: ${summaryLine}`;

      const ml = $('monitorsList');
      ml.innerHTML = '';
      for (const d of p.displays) {
        const div = document.createElement('div');
        div.className = 'mon-item';
        div.innerHTML = `<div><div style="font-weight:600;font-size:12px">${d.titleLine}</div>
          <div style="font-size:11px;color:var(--muted)">${d.telemetryLine}</div>
          <div style="font-size:11px;color:var(--accent)">${d.protectionLine}</div></div>
          <select aria-label="Panel override for ${d.titleLine}" data-mk="${d.monitorKey}">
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
      $('wizAuditionBtn').textContent = auditionOn ? '🔊 Audition: ON' : '🔊 Audition Sound';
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

    const deriveWizardStateFromCfg = (c) => ({
      currentStep: 0,
      pacingId: c.behaviorMode === 'Canonical' ? (c.animationSpeed >= 1.25 ? 'overclocked_surge' : 'canonical_film') : (c.animationSpeed <= 0.78 ? 'zen_stillness' : 'calm_default'),
      presetCategoryFilter: 'All',
      presetId: c.preset || 'operator',
      scaleGlowId: 'calibrated_default',
      colorId: !c.useCustomColor ? 'preset_authentic' : c.customSaturation <= 0.20 ? 'silver_ink' : (c.customHueDegrees >= 128 && c.customHueDegrees <= 160) ? 'phosphor_1999' : (c.customHueDegrees >= 90 && c.customHueDegrees < 128) ? 'reloaded_green' : (c.customHueDegrees >= 25 && c.customHueDegrees <= 65) ? 'amber_terminal' : (c.customHueDegrees >= 165 && c.customHueDegrees <= 210) ? 'cyber_cyan' : 'red_pill',
      fontOverride: c.fontOverride || '',
      mirrorGlyphsOverride: null,
      oledPowerId: c.powerMode === 'Performance' ? 'max_hz_perf' : c.powerMode === 'Efficiency' ? 'eco_whisper' : 'auto_smart',
      blankMinutes: c.blankAfterMinutes || 0,
      audioChoiceId: c.audioMode === 'LocalMusicLibrary' ? 'local_library' : c.audioMode === 'BundledCc0Stems' ? 'cc0_suite' : c.audioMode === 'ProceduralSynth' ? 'procedural_synth' : 'silent_off',
      audioReactiveRain: !!c.audioReactiveRain,
      showNowPlayingHud: !!c.showNowPlayingHud
    });

    const enterWizard = () => {
      preWizCfg = JSON.parse(JSON.stringify(cfg));
      preWizSimOled = $('simOledChk').checked;
      wiz = deriveWizardStateFromCfg(cfg);
      wizRotate = true;
      wizStep = 0;
      wizElapsed = 0;
      setSurface('wizard');
    };

    const cancelWizardToManual = async () => {
      if (preWizCfg) {
        cfg = JSON.parse(JSON.stringify(preWizCfg));
        $('simOledChk').checked = preWizSimOled;
      }
      cfg.firstRunCompleted = true;
      setSurface('manual');
      syncControlsFromConfig();
      const p = await api('api/preview', { config: cfg, simulateOled: $('simOledChk').checked });
      applyPreviewResponse(p);
    };

    const setSurface = (name) => {
      activeSurface = name;
      $('welcomePanel').classList.toggle('hidden', name !== 'welcome');
      $('wizardPanel').classList.toggle('hidden', name !== 'wizard');
      $('manualPanel').classList.toggle('hidden', name !== 'manual');
      $('demoBanner').classList.toggle('hidden', name !== 'wizard');
      if (name === 'wizard') renderWizard();
    };

    const applyPresetDefaultsClient = async (presetName, behaviorModeOverride) => {
      const res = await api('api/apply-preset', {
        preset: presetName,
        behaviorMode: behaviorModeOverride || cfg.behaviorMode,
        config: cfg,
        simulateOled: $('simOledChk').checked
      });
      cfg = res.config;
      syncControlsFromConfig();
      applyPreviewResponse(res.preview);
    };

    const getWizardStepItems = () => {
      const [, , , , listKey] = WIZ_STEPS[wizStep];
      if (!listKey || !S || !S.wizard[listKey]) return [];
      const raw = S.wizard[listKey];
      return listKey === 'presets' ? raw.filter(p => matchesEra(p, wiz.presetCategoryFilter || 'All')) : raw;
    };

    const stepWizardOption = (delta) => {
      if (wizStep >= 6) return;
      wizRotate = false;
      wizElapsed = 0;
      const [, , , , , field] = WIZ_STEPS[wizStep];
      const arr = getWizardStepItems();
      if (field && arr.length > 0) {
        const idx = arr.findIndex(x => x.id === wiz[field]);
        wiz[field] = arr[(idx + delta + arr.length) % arr.length].id;
        renderWizard();
      }
    };

    const renderWizard = async () => {
      const tabs = $('wizTabs');
      tabs.innerHTML = '';
      WIZ_STEPS.forEach((st, idx) => {
        const b = document.createElement('button');
        b.type = 'button';
        b.role = 'tab';
        b.setAttribute('aria-selected', idx === wizStep ? 'true' : 'false');
        b.className = 'btn btn-pill' + (idx === wizStep ? ' btn-outline' : '');
        b.textContent = st[0];
        b.onclick = () => { wizStep = idx; wizElapsed = 0; renderWizard(); };
        tabs.appendChild(b);
      });
      const [, tag, title, sub, listKey, field] = WIZ_STEPS[wizStep];
      $('wizStepTag').textContent = tag;
      $('wizStepTitle').textContent = title;
      $('wizStepSub').textContent = sub;
      $('wizPrevStep').disabled = wizStep === 0;
      $('wizRotateBar').classList.toggle('hidden', wizStep === 6);
      $('wizNextStep').classList.toggle('hidden', wizStep === 6);
      $('wizFinishBtn').classList.toggle('hidden', wizStep !== 6);
      $('wizFilterRow').classList.toggle('hidden', wizStep !== 1);
      $('wizTypographyExtras').classList.toggle('hidden', wizStep !== 3);
      $('wizSleepExtras').classList.toggle('hidden', wizStep !== 4);
      $('wizAudioExtras').classList.toggle('hidden', wizStep !== 5);
      $('wizSummaryBox').classList.toggle('hidden', wizStep !== 6);
      $('wizFinishActions').classList.toggle('hidden', wizStep !== 6);

      $('wizRotateToggle').textContent = wizRotate ? '⟳ Auto-Rotate Demo: ON' : '▶ Resume Auto-Rotate';
      $('demoBadge').textContent = (wizRotate && wizStep < 6) ? '⟳ LIVE DEMO ROTATION' : '✦ SELECTED PREVIEW';
      $('demoStepHint').textContent = wizStep === 6 ? 'Final Review' : (wizRotate ? 'Auto-cycling (3.6s)' : 'Locked');

      document.querySelectorAll('.wiz-era-pill').forEach(b => {
        b.classList.toggle('btn-outline', b.dataset.era === (wiz.presetCategoryFilter || 'All'));
      });
      document.querySelectorAll('.wiz-sleep-pill').forEach(b => {
        b.classList.toggle('btn-outline', parseInt(b.dataset.mins, 10) === (wiz.blankMinutes || 0));
      });

      const cardsBox = $('wizCards');
      cardsBox.innerHTML = '';
      if (listKey) {
        for (const item of getWizardStepItems()) {
          const c = document.createElement('div');
          const isSel = wiz[field] === item.id;
          c.className = 'wiz-card' + (isSel ? ' active' : '');
          c.tabIndex = 0;
          c.setAttribute('role', 'option');
          c.setAttribute('aria-selected', isSel ? 'true' : 'false');
          c.innerHTML = `<div><div class="wiz-title">${isSel ? '● ' : '○ '}${item.title}</div><div class="wiz-sub">${item.subtitle}</div></div>` +
            (item.badge ? `<span class="badge">${item.badge}</span>` : '');
          bindCardKeyActivate(c, () => { wiz[field] = item.id; wizRotate = false; renderWizard(); });
          cardsBox.appendChild(c);
        }
      }
      await applyWizToServer();
    };

    const applyWizToServer = async () => {
      const res = await api('api/wizard-apply', wiz);
      cfg = res.config;
      $('simOledChk').checked = res.simulateOled;
      $('wizFontSel').value = wiz.fontOverride || '';
      $('wizMirrorChk').checked = !!cfg.glyphFlip;
      $('wizBeatChk').checked = !!wiz.audioReactiveRain;
      $('wizHudChk').checked = !!wiz.showNowPlayingHud;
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
      if (activeSurface !== 'wizard' || !wizRotate || wizStep >= 6 || !S) return;
      wizElapsed += 90;
      $('demoBar').style.width = Math.min(100, (wizElapsed / 3600) * 100).toFixed(1) + '%';
      if (wizElapsed >= 3600) {
        wizElapsed = 0;
        const [, , , , , field] = WIZ_STEPS[wizStep];
        const arr = getWizardStepItems();
        if (field && arr.length > 0) {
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
      wiz.presetCategoryFilter = wiz.presetCategoryFilter || 'All';

      $('verBadge').textContent = S.versionBadge;
      $('buildStamp').textContent = S.buildStamp;
      $('platformHint').textContent = `${S.platform} · Live GPU preview`;
      $('footerPath').textContent = `Zero-daemon standalone · Config: ${S.configPath} · Shortcuts: Ctrl+S Save · F5 Test · Esc Close`;
      if (S.isMobile) {
        $('installBtn').classList.add('hidden');
        $('testFsBtn').textContent = '▶ Fullscreen Rain';
        $('wizTestFsBtn').textContent = '▶ Fullscreen Rain';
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

      const fontOptionsHtml = S.fonts.map(f => `<option value="${f}">${FONT_LABELS[f] || f || 'Preset Default'}</option>`).join('');
      $('fontSel').innerHTML = fontOptionsHtml;
      $('wizFontSel').innerHTML = fontOptionsHtml;
      $('modeCatalogSel').innerHTML = `<option value="auto">Auto — Mode's Default Matrix / Animatrix Tag Profile</option>` +
        S.catalogEntries.map(e => `<option value="${e.id}">${e.title}</option>`).join('');
      $('modeCc0Sel').innerHTML = `<option value="auto">Auto — Mode's Default CC0 Stem</option>` +
        S.cc0Stems.map(s => `<option value="${s.id}">${s.displayName}</option>`).join('');

      syncControlsFromConfig();
      applyPreviewResponse(S.preview);

      if (FORCE_WIZ) enterWizard();
      else if (!cfg.firstRunCompleted) setSurface('welcome');
      else setSurface('manual');

      bindCardKeyActivate($('welStartWiz'), () => enterWizard());
      bindCardKeyActivate($('welDefaults'), async () => {
        wiz = { currentStep: 0, pacingId: 'calm_default', presetCategoryFilter: 'All', presetId: 'operator', scaleGlowId: 'calibrated_default', colorId: 'preset_authentic', fontOverride: '', mirrorGlyphsOverride: null, oledPowerId: 'auto_smart', blankMinutes: 0, audioChoiceId: 'silent_off', audioReactiveRain: false, showNowPlayingHud: false };
        await applyWizToServer();
        cfg.firstRunCompleted = true;
        await api('api/save', { config: cfg, close: false });
        setSurface('manual');
      });
      bindCardKeyActivate($('welManual'), () => { cfg.firstRunCompleted = true; setSurface('manual'); });

      $('openWizBtn').onclick = $('manualWizBtn').onclick = () => enterWizard();
      $('wizToManualBtn').onclick = () => cancelWizardToManual();
      $('wizKeepManualBtn').onclick = () => { cfg.firstRunCompleted = true; setSurface('manual'); };
      $('wizDefaultsBtn').onclick = async () => {
        auditionOn = false;
        wiz = { currentStep: 0, pacingId: 'calm_default', presetCategoryFilter: 'All', presetId: 'operator', scaleGlowId: 'calibrated_default', colorId: 'preset_authentic', fontOverride: '', mirrorGlyphsOverride: null, oledPowerId: 'auto_smart', blankMinutes: 0, audioChoiceId: 'silent_off', audioReactiveRain: false, showNowPlayingHud: false };
        await applyWizToServer();
        cfg.firstRunCompleted = true;
        await api('api/save', { config: cfg, close: false });
        setSurface('manual');
      };
      $('wizRotateToggle').onclick = () => { wizRotate = !wizRotate; wizElapsed = 0; renderWizard(); };
      $('wizPrevOpt').onclick = () => stepWizardOption(-1);
      $('wizNextOpt').onclick = () => stepWizardOption(+1);
      $('wizPrevStep').onclick = () => { if (wizStep > 0) { wizStep--; wizElapsed = 0; renderWizard(); } };
      $('wizNextStep').onclick = () => { if (wizStep < 6) { wizStep++; wizElapsed = 0; renderWizard(); } };
      $('wizFinishBtn').onclick = () => api('api/save', { config: cfg, close: true });

      document.querySelectorAll('.wiz-era-pill').forEach(b => b.onclick = () => {
        wiz.presetCategoryFilter = b.dataset.era;
        const arr = getWizardStepItems();
        if (arr.length > 0 && !arr.some(x => x.id === wiz.presetId)) wiz.presetId = arr[0].id;
        wizElapsed = 0;
        renderWizard();
      });
      $('wizFontSel').onchange = (e) => { wiz.fontOverride = e.target.value; wizRotate = false; applyWizToServer(); };
      $('wizMirrorChk').onchange = (e) => { wiz.mirrorGlyphsOverride = e.target.checked; wizRotate = false; applyWizToServer(); };
      document.querySelectorAll('.wiz-sleep-pill').forEach(b => b.onclick = () => {
        wiz.blankMinutes = parseInt(b.dataset.mins, 10) || 0;
        renderWizard();
      });
      $('wizBeatChk').onchange = (e) => { wiz.audioReactiveRain = e.target.checked; wizRotate = false; applyWizToServer(); };
      $('wizHudChk').onchange = (e) => { wiz.showNowPlayingHud = e.target.checked; wizRotate = false; applyWizToServer(); };
      $('wizScanBtn').onclick = async () => {
        cfg.localAudioPath = $('wizMusicPath').value.trim();
        const lib = await api('api/scan-library', { path: cfg.localAudioPath });
        S.library = lib; $('localIndexStatus').textContent = lib.statusLine;
        schedulePreview(true);
      };

      document.querySelectorAll('.manual-era-pill').forEach(b => b.onclick = () => {
        manualEraFilter = b.dataset.era;
        const matching = S.presets.filter(p => matchesEra(p, manualEraFilter));
        if (matching.length > 0 && !matching.some(p => p.id === cfg.preset)) {
          applyPresetDefaultsClient(matching[0].id);
        } else {
          populateManualPresetSelect();
        }
      });

      bindCardKeyActivate($('modeCalmCard'), () => { if (cfg.behaviorMode !== 'Calm') applyPresetDefaultsClient(cfg.preset, 'Calm'); });
      bindCardKeyActivate($('modeCanonCard'), () => { if (cfg.behaviorMode !== 'Canonical') applyPresetDefaultsClient(cfg.preset, 'Canonical'); });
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
      $('orbitPeriodSlider').oninput = (e) => { cfg.oledOrbitPeriodSec = parseInt(e.target.value, 10); syncLabels(); schedulePreview(); };
      $('simOledChk').onchange = () => schedulePreview(true);

      $('auditionBtn').onclick = $('wizAuditionBtn').onclick = () => { auditionOn = !auditionOn; syncAudition(S.preview); };
      $('testFsBtn').onclick = $('wizTestFsBtn').onclick = () => api('api/test-fullscreen', {});
      $('installBtn').onclick = async () => { const r = await api('api/install', {}); $('installBtn').textContent = r.installed ? 'Installed ✓' : 'Install App / CLI'; alert(r.message); };
      $('creditsBtn').onclick = () => $('creditsModal').classList.remove('hidden');
      $('closeCreditsBtn').onclick = () => $('creditsModal').classList.add('hidden');

      $('exportProfileBtn').onclick = async () => {
        const res = await api('api/export-profile', { config: cfg });
        if (!res.ok) return;
        const blob = new Blob([res.profileJson], { type: 'application/json' });
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = res.fileName || 'MatrixCalmonical-profile.json';
        document.body.appendChild(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        $('previewStatus').textContent = `Exported portable profile: ${res.fileName} (local paths stripped)`;
      };

      $('importProfileBtn').onclick = () => $('importProfileInput').click();
      $('importProfileInput').onchange = async (ev) => {
        const file = ev.target.files && ev.target.files[0];
        ev.target.value = '';
        if (!file) return;
        const text = await file.text();
        const res = await api('api/import-profile', { profileJson: text, simulateOled: $('simOledChk').checked });
        if (!res.ok) {
          alert(res.error || 'Unable to import profile JSON.');
          return;
        }
        cfg = res.config;
        wiz = res.wizardState;
        wiz.presetCategoryFilter = 'All';
        manualEraFilter = 'All';
        syncControlsFromConfig();
        applyPreviewResponse(res.preview);
        if (activeSurface === 'wizard') renderWizard();
        $('previewStatus').textContent = `Imported profile '${file.name}' (${cfg.preset} · ${cfg.behaviorMode}) — click Save & Close to persist`;
      };

      $('resetAllBtn').onclick = async () => {
        auditionOn = false;
        manualEraFilter = 'All';
        wiz = { currentStep: 0, pacingId: 'calm_default', presetCategoryFilter: 'All', presetId: 'operator', scaleGlowId: 'calibrated_default', colorId: 'preset_authentic', fontOverride: '', mirrorGlyphsOverride: null, oledPowerId: 'auto_smart', blankMinutes: 0, audioChoiceId: 'silent_off', audioReactiveRain: false, showNowPlayingHud: false };
        await applyWizToServer();
      };
      $('cancelBtn').onclick = () => api('api/close', {});
      $('saveCloseBtn').onclick = () => api('api/save', { config: cfg, close: true });

      window.addEventListener('keydown', (e) => {
        const tag = (document.activeElement && document.activeElement.tagName) || '';
        const inField = ['INPUT', 'SELECT', 'TEXTAREA'].includes(tag);

        if ((e.ctrlKey || e.metaKey) && (e.key === 's' || e.key === 'S')) {
          e.preventDefault();
          $('saveCloseBtn').click();
          return;
        }
        if (e.key === 'F5' || ((e.ctrlKey || e.metaKey) && (e.key === 't' || e.key === 'T'))) {
          e.preventDefault();
          $('testFsBtn').click();
          return;
        }
        if (e.key === 'Escape') {
          if (!$('creditsModal').classList.contains('hidden')) {
            e.preventDefault();
            $('creditsModal').classList.add('hidden');
            return;
          }
          if (activeSurface === 'wizard') {
            e.preventDefault();
            cancelWizardToManual();
            return;
          }
          if (activeSurface === 'welcome') {
            e.preventDefault();
            cfg.firstRunCompleted = true;
            setSurface('manual');
            return;
          }
          if (!inField) {
            e.preventDefault();
            $('cancelBtn').click();
          }
          return;
        }
        if (activeSurface === 'wizard' && !inField && wizStep < 6) {
          if (e.key === 'ArrowLeft') { e.preventDefault(); stepWizardOption(-1); }
          else if (e.key === 'ArrowRight') { e.preventDefault(); stepWizardOption(+1); }
        }
      });
    });
  })();
  </script>
</body>
</html>
""";
}
