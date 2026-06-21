using System;
using UnityEditor;
using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// DAW-style editor window for trimming and processing AudioClips.
    /// All UI is drawn manually via GUI primitives — no EditorStyles chrome.
    /// Open via:  Tools > Audio > Audio Clip Cutter
    /// </summary>
    public class AudioClipCutterWindow : EditorWindow
    {
        // ─────────────────────────────────────────────────────────────────────
        //  Layout
        // ─────────────────────────────────────────────────────────────────────
        private const float WaveH        = 140f;
        private const float RulerH       = 20f;
        private const float TransportH   = 44f;
        private const float SidebarW     = 220f;
        private const float Pad          = 10f;
        private const float RowH         = 22f;
        private const float KnobSize     = 36f;
        private const int   WavTexW      = 1400;
        private const int   WavTexH      = 280;
        private const float HandleHit    = 12f;
        private const float HandleW      = 2f;

        // ─────────────────────────────────────────────────────────────────────
        //  DAW colour palette
        // ─────────────────────────────────────────────────────────────────────
        // Backgrounds
        static readonly Color C_AppBg      = HC("0E0E10");
        static readonly Color C_PanelBg    = HC("141418");
        static readonly Color C_SectionBg  = HC("1A1A1F");
        static readonly Color C_InputBg    = HC("0A0A0C");
        static readonly Color C_Border     = HC("2A2A32");
        static readonly Color C_BorderHi   = HC("3A3A48");
        // Accent / interactive
        static readonly Color C_Cyan       = HC("00D4FF");
        static readonly Color C_CyanDim    = new Color(0f, 0.83f, 1f, 0.18f);
        static readonly Color C_Green      = HC("2DCC70");
        static readonly Color C_GreenDim   = new Color(0.18f, 0.80f, 0.44f, 0.28f);
        static readonly Color C_Red        = HC("E74C3C");
        static readonly Color C_RedDim     = new Color(0.91f, 0.30f, 0.24f, 0.28f);
        static readonly Color C_Orange     = HC("F39C12");
        static readonly Color C_Yellow     = HC("F1C40F");
        // Text
        static readonly Color C_TextPri    = HC("E8E8F0");
        static readonly Color C_TextSec    = HC("7A7A90");
        static readonly Color C_TextDim    = HC("44445A");
        static readonly Color C_TextAccent = HC("00D4FF");
        // Waveform
        static readonly Color C_WavPeak    = new Color(0.00f, 0.83f, 1.00f, 0.90f);
        static readonly Color C_WavRms     = new Color(0.00f, 0.83f, 1.00f, 0.55f);
        static readonly Color C_WavBg      = HC("080810");
        // Transport buttons
        static readonly Color C_BtnBg      = HC("1E1E26");
        static readonly Color C_BtnHover   = HC("262632");
        static readonly Color C_BtnActive  = HC("00D4FF");

        // ─────────────────────────────────────────────────────────────────────
        //  State
        // ─────────────────────────────────────────────────────────────────────
        private AudioClip  sourceClip;
        private float[]    cachedSamples;
        private int        channels;
        private int        frequency;
        private Texture2D  waveformTex;

        private float startTime;
        private float endTime;

        private enum DragMode { None, Start, End, Region }
        private DragMode dragMode;
        private float    anchorTime;
        private bool     hoverStart, hoverEnd;

        // Processing
        private ProcessingOptions opts = ProcessingOptions.Default;

        // Export
        private string            outputFolder      = "Assets";
        private string            outputName        = "";
        private OutputFileFormat  fileFormat        = OutputFileFormat.Wav16;
        private ImportCompression importComp        = ImportCompression.Vorbis;
        private AudioClipLoadType loadType          = AudioClipLoadType.DecompressOnLoad;
        private float             compQuality       = 100f;
        private bool              overwrite         = true;

        // Sidebar scroll / section folds
        private Vector2 sideScroll;
        private bool    secFades      = true;
        private bool    secGain       = true;
        private bool    secReverse    = true;
        private bool    secStretch    = false;
        private bool    secXfade      = false;
        private bool    secExport     = true;

        // Hot-rect tracking for hover buttons
        private int  _hoverId   = -1;
        private bool _isPlaying = false;

        // ─────────────────────────────────────────────────────────────────────
        //  Init
        // ─────────────────────────────────────────────────────────────────────
        [MenuItem("Tools/Audio/Audio Clip Cutter")]
        public static void ShowWindow()
        {
            var w = GetWindow<AudioClipCutterWindow>();
            w.titleContent = new GUIContent("  ✂ Audio Cutter");
            w.minSize      = new Vector2(720, 520);
        }

        private void OnDisable()
        {
            AudioPreviewPlayer.StopAll();
            if (waveformTex != null) DestroyImmediate(waveformTex);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Root layout
        // ─────────────────────────────────────────────────────────────────────
        private void OnGUI()
        {
            // Full-window background
            EditorGUI.DrawRect(new Rect(0, 0, position.width, position.height), C_AppBg);

            float w = position.width;
            float h = position.height;

            // ── Top bar ──────────────────────────────────────────────────────
            float topBarH = 38f;
            DrawTopBar(new Rect(0, 0, w, topBarH));

            float y = topBarH + 1f;

            // ── Waveform + ruler ─────────────────────────────────────────────
            float waveAreaH = WaveH + RulerH;
            Rect  waveArea  = new Rect(0, y, w, waveAreaH);
            DrawWaveArea(waveArea);
            y += waveAreaH + 1f;

            // ── Transport bar ────────────────────────────────────────────────
            Rect  transRect = new Rect(0, y, w, TransportH);
            DrawTransportBar(transRect);
            y += TransportH + 1f;

            // ── Main content: sidebar right, empty left ───────────────────────
            float contentH = h - y;
            Rect  mainRect = new Rect(0, y, w, contentH);
            DrawMainContent(mainRect);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Top bar — clip picker + info strip
        // ─────────────────────────────────────────────────────────────────────
        private void DrawTopBar(Rect r)
        {
            EditorGUI.DrawRect(r, C_PanelBg);
            DrawBorderBottom(r, C_Border);

            float x = Pad;

            // App icon / name
            DrawLabel(new Rect(x, r.y + 4, 130, 18), "✂  AUDIO CUTTER", C_TextAccent, 11, true);
            x += 138f;

            // Divider
            EditorGUI.DrawRect(new Rect(x, r.y + 8, 1, r.height - 16), C_Border);
            x += 10f;

            // Clip field label
            DrawLabel(new Rect(x, r.y + 11, 38, 16), "CLIP", C_TextSec, 9, true);
            x += 42f;

            // Clip object field (Unity native — unavoidable for drag & drop)
            var fieldRect = new Rect(x, r.y + 8, 220, 22);
            DrawInputBg(fieldRect);
            EditorGUI.BeginChangeCheck();
            sourceClip = (AudioClip)EditorGUI.ObjectField(
                new Rect(fieldRect.x + 4, fieldRect.y + 2, fieldRect.width - 8, fieldRect.height - 4),
                sourceClip, typeof(AudioClip), false);
            if (EditorGUI.EndChangeCheck()) { AudioPreviewPlayer.StopAll(); LoadClipData(); }
            x += 228f;

            // Clip info
            if (sourceClip != null)
            {
                string info = $"{sourceClip.channels}ch  ·  {sourceClip.frequency / 1000f:0.0}kHz  ·  {sourceClip.length:0.000}s";
                DrawLabel(new Rect(x, r.y + 11, 220, 16), info, C_TextSec, 9, false);
            }
            else
            {
                DrawLabel(new Rect(x, r.y + 11, 220, 16), "No clip loaded", C_TextDim, 9, false);
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Waveform area
        // ─────────────────────────────────────────────────────────────────────
        private void DrawWaveArea(Rect area)
        {
            // Background
            EditorGUI.DrawRect(area, C_WavBg);

            Rect waveRect  = new Rect(area.x, area.y,       area.width, WaveH);
            Rect rulerRect = new Rect(area.x, area.y + WaveH, area.width, RulerH);

            if (waveformTex != null)
                GUI.DrawTexture(waveRect, waveformTex, ScaleMode.StretchToFill);

            if (sourceClip == null)
            {
                DrawCenteredLabel(waveRect, "Drag an AudioClip into the field above", C_TextDim, 10, false);
                DrawRuler(rulerRect);
                return;
            }

            float xS = XFromTime(startTime, waveRect);
            float xE = XFromTime(endTime,   waveRect);

            // Selection fill
            EditorGUI.DrawRect(new Rect(xS, waveRect.y, xE - xS, waveRect.height), C_CyanDim);

            // Fade overlays
            DrawFadeOverlay(waveRect, xS, xE, opts.FadeInSeconds, opts.FadeOutSeconds);

            // Crossfade indicator
            if (opts.LoopCrossfadeEnabled && opts.LoopCrossfadeSec > 0f)
                DrawCrossfadeIndicator(waveRect, xS, xE, opts.LoopCrossfadeSec);

            // Handles
            DrawHandle(xS, waveRect, C_Green,  hoverStart, true);
            DrawHandle(xE, waveRect, C_Red,    hoverEnd,   false);

            // Ruler
            DrawRuler(rulerRect);

            // Selection time overlay on ruler
            DrawSelectionOnRuler(rulerRect, xS, xE);

            // Mouse input
            HandleWaveformInput(waveRect, xS, xE);
        }

        private void DrawHandle(float x, Rect r, Color col, bool hovered, bool isStart)
        {
            if (hovered)
            {
                Color glow = new Color(col.r, col.g, col.b, 0.15f);
                EditorGUI.DrawRect(new Rect(x - 8, r.y, 16, r.height), glow);
            }

            // Bar
            EditorGUI.DrawRect(new Rect(x - HandleW * 0.5f, r.y, HandleW, r.height), col);

            // Triangle cap
            float capW = 8f, capH = 10f;
            float capX = isStart ? x : x - capW;
            DrawFilledTriangle(new Rect(capX, r.y, capW, capH), col, isStart);

            // Time label
            float time = isStart ? startTime : endTime;
            string label = FormatTime(time);
            float lx = isStart ? x + 4 : x - 34;
            DrawLabel(new Rect(lx, r.y + capH + 2, 32, 12), label, col, 8, false);
        }

        private void DrawFilledTriangle(Rect r, Color col, bool pointRight)
        {
            // Approximate with rects — true triangle via pixel math
            int steps = (int)r.height;
            for (int i = 0; i < steps; i++)
            {
                float t    = (float)i / steps;
                float rowW = pointRight ? r.width * t : r.width * (1f - t);
                float rowX = pointRight ? r.x + r.width - rowW : r.x;
                EditorGUI.DrawRect(new Rect(rowX, r.y + i, Mathf.Max(1, rowW), 1), col);
            }
        }

        private void DrawFadeOverlay(Rect r, float xS, float xE, float fadeIn, float fadeOut)
        {
            float selW = Mathf.Max(1f, xE - xS);
            float selT = endTime - startTime;
            if (selT <= 0f) return;
            const int steps = 48;

            if (fadeIn > 0f)
            {
                float fw = selW * Mathf.Clamp01(fadeIn / selT);
                for (int i = 0; i < steps; i++)
                {
                    float t0 = (float)i / steps, t1 = (float)(i + 1) / steps;
                    float alpha = Mathf.Lerp(0f, 0.55f, (t0 + t1) * 0.5f);
                    Color c = new Color(C_Green.r, C_Green.g, C_Green.b, alpha);
                    float fh = r.height * t1;
                    EditorGUI.DrawRect(new Rect(xS + t0 * fw, r.y + r.height - fh, (t1 - t0) * fw, fh), c);
                }
            }
            if (fadeOut > 0f)
            {
                float fw = selW * Mathf.Clamp01(fadeOut / selT);
                for (int i = 0; i < steps; i++)
                {
                    float t0 = (float)i / steps, t1 = (float)(i + 1) / steps;
                    float alpha = Mathf.Lerp(0.55f, 0f, (t0 + t1) * 0.5f);
                    Color c = new Color(C_Red.r, C_Red.g, C_Red.b, alpha);
                    float fh = r.height * (1f - t0);
                    EditorGUI.DrawRect(new Rect(xE - fw + t0 * fw, r.y + r.height - fh, (t1 - t0) * fw, fh), c);
                }
            }
        }

        private void DrawCrossfadeIndicator(Rect r, float xS, float xE, float xfadeSec)
        {
            float selT = endTime - startTime;
            if (selT <= 0f) return;
            float xfW = (xE - xS) * Mathf.Clamp01(xfadeSec / selT);
            Color xc  = new Color(C_Orange.r, C_Orange.g, C_Orange.b, 0.25f);
            // Start region
            EditorGUI.DrawRect(new Rect(xS, r.y, xfW, r.height), xc);
            // End region
            EditorGUI.DrawRect(new Rect(xE - xfW, r.y, xfW, r.height), xc);
            // Labels
            DrawLabel(new Rect(xS + 2, r.y + 2, 50, 12), "XFADE", C_Orange, 8, true);
        }

        private void DrawRuler(Rect r)
        {
            EditorGUI.DrawRect(r, C_PanelBg);
            DrawBorderBottom(r, C_Border);

            if (sourceClip == null) return;

            float len      = sourceClip.length;
            float interval = NiceInterval(len, r.width, 55f);

            for (float t = 0f; t <= len + interval * 0.001f; t += interval)
            {
                float x = Mathf.Lerp(r.x, r.xMax, t / len);
                // Major tick
                EditorGUI.DrawRect(new Rect(x, r.y, 1, r.height * 0.4f), C_BorderHi);
                DrawLabel(new Rect(x + 3, r.y + 3, 38, 12), FormatTime(t), C_TextDim, 8, false);

                // Minor ticks (halves)
                float half = t + interval * 0.5f;
                if (half < len)
                {
                    float xh = Mathf.Lerp(r.x, r.xMax, half / len);
                    EditorGUI.DrawRect(new Rect(xh, r.y, 1, r.height * 0.25f), C_TextDim);
                }
            }
        }

        private void DrawSelectionOnRuler(Rect r, float xS, float xE)
        {
            // Cyan underline on ruler spanning selection
            EditorGUI.DrawRect(new Rect(xS, r.yMax - 2, xE - xS, 2), C_Cyan);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Transport bar
        // ─────────────────────────────────────────────────────────────────────
        private void DrawTransportBar(Rect r)
        {
            EditorGUI.DrawRect(r, C_PanelBg);
            DrawBorderTop(r,    C_Border);
            DrawBorderBottom(r, C_Border);

            float x  = Pad;
            float by = r.y + (r.height - 28f) * 0.5f;

            // Playback buttons
            bool canPlay = sourceClip != null && cachedSamples != null;

            if (TransportButton(new Rect(x, by, 90, 28), "▶  SELECTION", 0, canPlay))
            {
                PlaySelectionPreview(); _isPlaying = true;
            }
            x += 96f;

            if (TransportButton(new Rect(x, by, 80, 28), "▶  FULL", 1, canPlay))
            {
                AudioPreviewPlayer.Play(sourceClip); _isPlaying = true;
            }
            x += 86f;

            if (TransportButton(new Rect(x, by, 60, 28), "■  STOP", 2, true))
            {
                AudioPreviewPlayer.StopAll(); _isPlaying = false;
            }
            x += 70f;

            // Divider
            EditorGUI.DrawRect(new Rect(x, r.y + 8, 1, r.height - 16), C_Border);
            x += 12f;

            // Time readout
            if (sourceClip != null)
            {
                DrawLabel(new Rect(x, r.y + 5,  80, 14), "START",    C_TextSec, 8,  true);
                DrawLabel(new Rect(x, r.y + 17, 80, 18), FormatTime(startTime), C_Cyan, 13, false);
                x += 88f;

                DrawLabel(new Rect(x, r.y + 5,  60, 14), "END",      C_TextSec, 8,  true);
                DrawLabel(new Rect(x, r.y + 17, 80, 18), FormatTime(endTime),   C_Red,  13, false);
                x += 88f;

                float dur = endTime - startTime;
                DrawLabel(new Rect(x, r.y + 5,  80, 14), "DURATION", C_TextSec, 8,  true);
                DrawLabel(new Rect(x, r.y + 17, 80, 18), FormatTime(dur),       C_TextPri, 13, false);
                x += 96f;

                // Editable start / end via float fields (small)
                EditorGUI.DrawRect(new Rect(x, r.y + 8, 1, r.height - 16), C_Border);
                x += 12f;

                DrawLabel(new Rect(x, r.y + 6, 20, 10), "IN", C_TextSec, 8, true);
                DrawInputBg(new Rect(x, r.y + 16, 64, 18));
                float newS = EditorGUI.FloatField(new Rect(x + 3, r.y + 17, 58, 16), startTime, DawFloatStyle());
                x += 72f;

                DrawLabel(new Rect(x, r.y + 6, 24, 10), "OUT", C_TextSec, 8, true);
                DrawInputBg(new Rect(x, r.y + 16, 64, 18));
                float newE = EditorGUI.FloatField(new Rect(x + 3, r.y + 17, 58, 16), endTime, DawFloatStyle());
                x += 72f;

                // Clamp & apply
                newS = Mathf.Clamp(newS, 0f, sourceClip.length);
                newE = Mathf.Clamp(newE, 0f, sourceClip.length);
                if (newE - newS < 0.01f) newE = Mathf.Min(sourceClip.length, newS + 0.01f);
                if (!Mathf.Approximately(newS, startTime) || !Mathf.Approximately(newE, endTime))
                {
                    startTime = newS; endTime = newE; Repaint();
                }
            }

            // Warning if no preview API
            if (!AudioPreviewPlayer.IsAvailable)
            {
                float warningX = r.xMax - 260f;
                DrawLabel(new Rect(warningX, r.y + 8, 250, 28),
                    "⚠  Preview API unavailable in this Unity version",
                    C_Orange, 9, false);
            }
        }

        private bool TransportButton(Rect r, string label, int id, bool enabled)
        {
            bool hover   = r.Contains(Event.current.mousePosition);
            bool active  = enabled && hover && Event.current.type == EventType.MouseDown;
            bool clicked = enabled && hover && Event.current.type == EventType.MouseUp;

            Color bg  = !enabled  ? new Color(0.12f, 0.12f, 0.15f, 1f)
                      : hover     ? C_BtnHover
                      :             C_BtnBg;
            Color col = !enabled  ? C_TextDim
                      : hover     ? C_Cyan
                      :             C_TextPri;

            // Border
            EditorGUI.DrawRect(r, C_Border);
            EditorGUI.DrawRect(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), bg);

            var style = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize  = 10,
                fontStyle = FontStyle.Bold
            };
            style.normal.textColor = col;
            GUI.Label(r, label, style);

            if (hover && enabled)
            {
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                if (Event.current.type == EventType.MouseUp) { Event.current.Use(); return true; }
            }
            return false;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Main content — sidebar on right, placeholder left
        // ─────────────────────────────────────────────────────────────────────
        private void DrawMainContent(Rect r)
        {
            // Left area (could hold a channel strip / meters later)
            Rect leftRect    = new Rect(r.x, r.y, r.width - SidebarW - 1, r.height);
            Rect dividerRect = new Rect(r.xMax - SidebarW - 1, r.y, 1, r.height);
            Rect sideRect    = new Rect(r.xMax - SidebarW,     r.y, SidebarW, r.height);

            DrawLeftPanel(leftRect);
            EditorGUI.DrawRect(dividerRect, C_Border);
            DrawSidebar(sideRect);
        }

        private void DrawLeftPanel(Rect r)
        {
            EditorGUI.DrawRect(r, C_AppBg);

            if (sourceClip == null)
            {
                DrawCenteredLabel(r, "← Assign a clip and drag handles on the waveform", C_TextDim, 10, false);
                return;
            }

            // Peak / RMS meters — cosmetic readout
            float cx = r.x + Pad;
            float cy = r.y + Pad;

            DrawLabel(new Rect(cx, cy, 120, 14), "CLIP INFO", C_TextSec, 9, true);
            cy += 18f;

            string[] rows =
            {
                $"Channels   {sourceClip.channels}",
                $"Sample rate  {sourceClip.frequency:N0} Hz",
                $"Length   {sourceClip.length:0.000} s",
                $"Selection   {(endTime - startTime):0.000} s",
            };
            if (opts.TimeStretchEnabled && !Mathf.Approximately(opts.TimeStretchRatio, 1f))
                rows = new string[]
                {
                    rows[0], rows[1], rows[2], rows[3],
                    $"Output dur   {(endTime - startTime) * opts.TimeStretchRatio:0.000} s  (×{opts.TimeStretchRatio:0.00})"
                };

            foreach (string row in rows)
            {
                string[] parts = row.Split(new[]{'.'}, 2); // use split on first space region
                DrawLabel(new Rect(cx, cy, r.width - Pad * 2, 16), row, C_TextSec, 9, false);
                cy += 17f;
            }

            // Active effects badges
            cy += 8f;
            DrawLabel(new Rect(cx, cy, 100, 14), "ACTIVE FX", C_TextSec, 9, true);
            cy += 18f;

            void Badge(string name, bool on, Color col)
            {
                Color bg  = on ? new Color(col.r, col.g, col.b, 0.20f) : C_SectionBg;
                Color txt = on ? col : C_TextDim;
                EditorGUI.DrawRect(new Rect(cx, cy, 90, 16), bg);
                DrawLabel(new Rect(cx + 3, cy + 1, 84, 14), name, txt, 8, true);
                cy += 20f;
            }

            Badge("FADE IN",    opts.FadeInSeconds  > 0f,              C_Green);
            Badge("FADE OUT",   opts.FadeOutSeconds > 0f,              C_Red);
            Badge("GAIN",       !Mathf.Approximately(opts.GainDb, 0f), C_Cyan);
            Badge("NORMALIZE",  opts.Normalize,                        C_Yellow);
            Badge("REVERSE",    opts.Reverse,                          C_Orange);
            Badge("TIME STRETCH", opts.TimeStretchEnabled,             C_Cyan);
            Badge("LOOP XFADE", opts.LoopCrossfadeEnabled,             C_Orange);
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Sidebar — scrollable section list
        // ─────────────────────────────────────────────────────────────────────
        private void DrawSidebar(Rect r)
        {
            EditorGUI.DrawRect(r, C_PanelBg);

            // Begin scroll
            Rect viewRect = new Rect(r.x, r.y, r.width, r.height);
            Rect contentRect = new Rect(r.x, r.y, r.width - 14, 2000); // tall enough
            sideScroll = GUI.BeginScrollView(viewRect, sideScroll, contentRect, false, false);

            float x  = r.x + 1;
            float y  = r.y + Pad * 0.5f;
            float sw = r.width - 2;

            y = DrawSection(x, y, sw, ref secFades,   "FADES",        DrawFadesContent);
            y = DrawSection(x, y, sw, ref secGain,    "GAIN",         DrawGainContent);
            y = DrawSection(x, y, sw, ref secReverse, "REVERSE",      DrawReverseContent);
            y = DrawSection(x, y, sw, ref secStretch, "TIME STRETCH", DrawStretchContent);
            y = DrawSection(x, y, sw, ref secXfade,   "LOOP XFADE",  DrawXfadeContent);
            y = DrawSection(x, y, sw, ref secExport,  "EXPORT",       DrawExportContent);

            // Export button pinned inside scroll at bottom of sections
            GUILayout.Space(y - r.y + 8);

            GUI.EndScrollView();
        }

        private delegate float SectionDrawer(float x, float y, float w);

        private float DrawSection(float x, float y, float w, ref bool open, string title, SectionDrawer drawer)
        {
            // Header
            Rect hdr = new Rect(x, y, w, 26);
            EditorGUI.DrawRect(hdr, C_SectionBg);
            DrawBorderBottom(hdr, C_Border);

            // Fold arrow
            string arrow = open ? "▾" : "▸";
            DrawLabel(new Rect(x + 6, y + 5, 14, 16), arrow, C_TextSec, 10, false);
            DrawLabel(new Rect(x + 20, y + 6, w - 28, 14), title, C_TextAccent, 9, true);

            if (GUI.Button(hdr, GUIContent.none, GUIStyle.none)) open = !open;
            EditorGUIUtility.AddCursorRect(hdr, MouseCursor.Link);

            y += 26f;
            if (!open) return y + 2f;

            // Content
            float contentX = x + 1;
            float contentW = w - 2;
            float startY   = y;

            y = drawer(contentX, y, contentW);
            y += 4f;

            // Content background (drawn behind, use EditorGUI.DrawRect before content)
            Rect contentBg = new Rect(contentX, startY, contentW, y - startY);
            // Can't draw behind in IMGUI — border instead
            EditorGUI.DrawRect(new Rect(contentX, startY, 1, y - startY), C_Border);
            EditorGUI.DrawRect(new Rect(contentX + contentW - 1, startY, 1, y - startY), C_Border);
            EditorGUI.DrawRect(new Rect(contentX, y - 1, contentW, 1), C_Border);

            return y + 4f;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Section content drawers
        // ─────────────────────────────────────────────────────────────────────
        private float DrawFadesContent(float x, float y, float w)
        {
            float maxFade = sourceClip != null ? Mathf.Min(2f, (endTime - startTime) * 0.5f) : 2f;

            y += 6f;
            EditorGUI.BeginChangeCheck();
            y = DawSlider(x, y, w, "FADE IN",  ref opts.FadeInSeconds,  0f, maxFade, C_Green,  "s");
            y += 4f;
            y = DawSlider(x, y, w, "FADE OUT", ref opts.FadeOutSeconds, 0f, maxFade, C_Red,    "s");
            if (EditorGUI.EndChangeCheck()) Repaint();
            return y;
        }

        private float DrawGainContent(float x, float y, float w)
        {
            y += 6f;
            y = DawSlider(x, y, w, "GAIN",      ref opts.GainDb,  -24f, 24f, C_Cyan, "dB");
            y += 4f;
            opts.Normalize = DawToggle(x, y, w, "NORMALIZE TO -0.1 dBFS", opts.Normalize, C_Yellow);
            y += RowH;

            // Reset button
            y += 4f;
            if (DawButton(new Rect(x + w - 58, y, 54, 18), "RESET GAIN"))
                opts.GainDb = 0f;
            y += 22f;
            return y;
        }

        private float DrawReverseContent(float x, float y, float w)
        {
            y += 6f;
            opts.Reverse = DawToggle(x, y, w, "REVERSE AUDIO", opts.Reverse, C_Orange);
            y += RowH + 8f;
            return y;
        }

        private float DrawStretchContent(float x, float y, float w)
        {
            y += 6f;
            opts.TimeStretchEnabled = DawToggle(x, y, w, "ENABLE TIME STRETCH", opts.TimeStretchEnabled, C_Cyan);
            y += RowH + 4f;

            using (new EditorGUI.DisabledScope(!opts.TimeStretchEnabled))
            {
                y = DawSlider(x, y, w, "RATIO", ref opts.TimeStretchRatio, 0.25f, 4f, C_Cyan, "×");
                y += 6f;

                // Preset buttons
                float bw = (w - Pad * 2f - 8f) / 3f;
                float bx = x + Pad;
                if (DawButton(new Rect(bx,            y, bw, 18), "0.5×")) opts.TimeStretchRatio = 0.5f;
                if (DawButton(new Rect(bx + bw + 4,   y, bw, 18), "1×"))   opts.TimeStretchRatio = 1.0f;
                if (DawButton(new Rect(bx + (bw+4)*2, y, bw, 18), "2×"))   opts.TimeStretchRatio = 2.0f;
                y += 22f;

                if (sourceClip != null)
                {
                    float dur = (endTime - startTime) * opts.TimeStretchRatio;
                    DrawLabel(new Rect(x + Pad, y, w - Pad * 2, 14),
                        $"Output: {dur:0.000} s", C_TextSec, 9, false);
                    y += 16f;
                }

                DrawLabel(new Rect(x + Pad, y, w - Pad * 2, 24),
                    "OLA algorithm. Best for percussive / non-tonal content.", C_TextDim, 8, false);
                y += 26f;
            }
            return y;
        }

        private float DrawXfadeContent(float x, float y, float w)
        {
            y += 6f;
            opts.LoopCrossfadeEnabled = DawToggle(x, y, w, "ENABLE LOOP CROSSFADE", opts.LoopCrossfadeEnabled, C_Orange);
            y += RowH + 4f;

            using (new EditorGUI.DisabledScope(!opts.LoopCrossfadeEnabled))
            {
                float maxXf = sourceClip != null
                    ? Mathf.Min(0.5f, (endTime - startTime) * 0.4f) : 0.5f;
                maxXf = Mathf.Max(0.001f, maxXf);
                y = DawSlider(x, y, w, "XFADE", ref opts.LoopCrossfadeSec, 0.001f, maxXf, C_Orange, "s");
                y += 4f;

                DrawLabel(new Rect(x + Pad, y, w - Pad * 2, 24),
                    "Cosine crossfade at loop point.\nEliminates clicks when looping.", C_TextDim, 8, false);
                y += 28f;
            }
            return y;
        }

        private float DrawExportContent(float x, float y, float w)
        {
            y += 6f;
            float fw = w - Pad * 2f;
            float fx = x + Pad;

            // Output folder
            DrawLabel(new Rect(fx, y, fw, 11), "OUTPUT FOLDER", C_TextSec, 8, true);
            y += 13f;
            DrawInputBg(new Rect(fx, y, fw - 22, 18));
            outputFolder = EditorGUI.TextField(
                new Rect(fx + 3, y + 1, fw - 28, 16), outputFolder, DawTextStyle());
            if (GUI.Button(new Rect(fx + fw - 18, y, 18, 18), "…", DawMiniButtonStyle()))
            {
                string p = EditorUtility.OpenFolderPanel("Output folder", Application.dataPath, "");
                if (!string.IsNullOrEmpty(p))
                    outputFolder = p.StartsWith(Application.dataPath)
                        ? "Assets" + p.Substring(Application.dataPath.Length) : p;
            }
            y += 22f;

            // File name
            DrawLabel(new Rect(fx, y, fw, 11), "FILE NAME", C_TextSec, 8, true);
            y += 13f;
            DrawInputBg(new Rect(fx, y, fw, 18));
            outputName = EditorGUI.TextField(
                new Rect(fx + 3, y + 1, fw - 6, 16), outputName, DawTextStyle());
            y += 22f;

            // Overwrite toggle
            overwrite = DawToggle(x, y, w, "OVERWRITE IF EXISTS", overwrite, C_TextSec);
            y += RowH + 2f;

            // File format
            DrawLabel(new Rect(fx, y, fw, 11), "FILE FORMAT", C_TextSec, 8, true);
            y += 13f;
            DrawInputBg(new Rect(fx, y, fw, 18));
            fileFormat = (OutputFileFormat)EditorGUI.Popup(
                new Rect(fx + 3, y + 1, fw - 6, 16),
                (int)fileFormat, ExportFormatInfo.FileFormatLabels, DawPopupStyle());
            y += 22f;

            // Import compression
            DrawLabel(new Rect(fx, y, fw, 11), "UNITY COMPRESSION", C_TextSec, 8, true);
            y += 13f;
            DrawInputBg(new Rect(fx, y, fw, 18));
            importComp = (ImportCompression)EditorGUI.Popup(
                new Rect(fx + 3, y + 1, fw - 6, 16),
                (int)importComp, ExportFormatInfo.ImportCompressionLabels, DawPopupStyle());
            y += 22f;

            // Load type
            DrawLabel(new Rect(fx, y, fw, 11), "LOAD TYPE", C_TextSec, 8, true);
            y += 13f;
            DrawInputBg(new Rect(fx, y, fw, 18));
            loadType = (AudioClipLoadType)EditorGUI.EnumPopup(
                new Rect(fx + 3, y + 1, fw - 6, 16),
                loadType, DawPopupStyle());
            y += 22f;

            // Quality
            bool hasQuality = importComp == ImportCompression.Vorbis || importComp == ImportCompression.MP3;
            if (hasQuality)
            {
                y = DawSlider(x, y, w, "QUALITY", ref compQuality, 1f, 100f, C_Cyan, "%");
            }

            y += 4f;

            // Hint
            string hint = ExportFormatInfo.FormatHint(fileFormat, importComp);
            DrawLabel(new Rect(fx, y, fw, 30), hint, C_TextDim, 8, false);
            y += 34f;

            // Export button
            bool canExport = !string.IsNullOrEmpty(outputName.Trim()) && sourceClip != null;
            Color btnBg  = canExport ? new Color(C_Cyan.r * 0.25f, C_Cyan.g * 0.25f, C_Cyan.b * 0.25f, 1f)
                                     : C_SectionBg;
            Color btnTxt = canExport ? C_Cyan : C_TextDim;
            Color btnBdr = canExport ? C_Cyan : C_Border;

            Rect exportBtn = new Rect(fx, y, fw, 32);
            EditorGUI.DrawRect(exportBtn, btnBdr);
            EditorGUI.DrawRect(new Rect(exportBtn.x + 1, exportBtn.y + 1,
                                        exportBtn.width - 2, exportBtn.height - 2), btnBg);

            var exportStyle = new GUIStyle
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize  = 11,
                fontStyle = FontStyle.Bold
            };
            exportStyle.normal.textColor = btnTxt;
            GUI.Label(exportBtn, "✂  CUT & EXPORT", exportStyle);

            if (canExport)
            {
                EditorGUIUtility.AddCursorRect(exportBtn, MouseCursor.Link);
                if (Event.current.type == EventType.MouseUp && exportBtn.Contains(Event.current.mousePosition))
                {
                    Event.current.Use();
                    DoExport();
                }
            }

            y += 36f;
            return y;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  DAW custom controls
        // ─────────────────────────────────────────────────────────────────────

        /// <summary>Custom horizontal slider with DAW aesthetics.</summary>
        private float DawSlider(float x, float y, float w, string label,
                                ref float value, float min, float max,
                                Color accent, string unit)
        {
            float px  = x + Pad;
            float pw  = w - Pad * 2f;
            float labelW = 70f;
            float valW   = 44f;
            float trackX = px + labelW + 4f;
            float trackW = pw - labelW - valW - 8f;

            // Label
            DrawLabel(new Rect(px, y + 3, labelW, 14), label, C_TextSec, 8, true);

            // Track bg
            Rect trackBg = new Rect(trackX, y + 7, trackW, 8);
            EditorGUI.DrawRect(trackBg, C_InputBg);
            EditorGUI.DrawRect(new Rect(trackBg.x, trackBg.y, trackBg.width, 1), C_Border);
            EditorGUI.DrawRect(new Rect(trackBg.x, trackBg.yMax - 1, trackBg.width, 1), C_Border);

            // Fill
            float t    = Mathf.InverseLerp(min, max, value);
            float fillW = trackW * t;
            if (fillW > 0)
            {
                Color fill = new Color(accent.r, accent.g, accent.b, 0.5f);
                EditorGUI.DrawRect(new Rect(trackBg.x, trackBg.y, fillW, trackBg.height), fill);
            }

            // Thumb
            float thumbX = trackBg.x + fillW - 3f;
            EditorGUI.DrawRect(new Rect(thumbX, y + 4, 6, 14), accent);

            // Value text
            string valStr = unit == "dB" ? $"{value:+0.0;-0.0;0.0}" : $"{value:0.00}";
            Rect valRect = new Rect(trackX + trackW + 4, y, valW, RowH);
            DrawInputBg(valRect);
            value = EditorGUI.FloatField(new Rect(valRect.x + 2, valRect.y + 3, valRect.width - 4, 16),
                                         value, DawFloatStyle());
            value = Mathf.Clamp(value, min, max);

            // Invisible slider over the track for dragging
            value = GUI.HorizontalSlider(
                new Rect(trackBg.x, y, trackBg.width, RowH),
                value, min, max, GUIStyle.none, GUIStyle.none);

            return y + RowH + 2f;
        }

        /// <summary>DAW-style toggle — coloured pill.</summary>
        private bool DawToggle(float x, float y, float w, string label, bool value, Color accent)
        {
            float px  = x + Pad;
            float pillW = 28f;
            float pillH = 14f;
            float pillY = y + (RowH - pillH) * 0.5f;

            // Pill track
            Color trackCol = value
                ? new Color(accent.r, accent.g, accent.b, 0.35f)
                : C_InputBg;
            Rect pill = new Rect(px, pillY, pillW, pillH);
            EditorGUI.DrawRect(pill, C_Border);
            EditorGUI.DrawRect(new Rect(pill.x + 1, pill.y + 1, pill.width - 2, pill.height - 2), trackCol);

            // Knob
            float knobX = value ? px + pillW - pillH + 1 : px + 1;
            Color knobCol = value ? accent : C_TextDim;
            EditorGUI.DrawRect(new Rect(knobX, pillY + 1, pillH - 2, pillH - 2), knobCol);

            // Label
            DrawLabel(new Rect(px + pillW + 8, y + 4, w - Pad * 2f - pillW - 8, 14), label, value ? accent : C_TextSec, 9, false);

            // Click
            if (Event.current.type == EventType.MouseUp &&
                new Rect(px, y, w - Pad, RowH).Contains(Event.current.mousePosition))
            {
                value = !value;
                Event.current.Use();
                Repaint();
            }
            EditorGUIUtility.AddCursorRect(new Rect(px, y, w - Pad, RowH), MouseCursor.Link);
            return value;
        }

        private bool DawButton(Rect r, string label)
        {
            bool hover = r.Contains(Event.current.mousePosition);
            Color bg   = hover ? C_BtnHover : C_BtnBg;
            EditorGUI.DrawRect(r, C_Border);
            EditorGUI.DrawRect(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), bg);

            var s = new GUIStyle { alignment = TextAnchor.MiddleCenter, fontSize = 8, fontStyle = FontStyle.Bold };
            s.normal.textColor = hover ? C_Cyan : C_TextPri;
            GUI.Label(r, label, s);

            if (hover)
            {
                EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
                if (Event.current.type == EventType.MouseUp) { Event.current.Use(); return true; }
            }
            return false;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  GUIStyle factories — keep DAW text fields / popups dark
        // ─────────────────────────────────────────────────────────────────────
        private GUIStyle DawFloatStyle()
        {
            var s = new GUIStyle(EditorStyles.numberField);
            s.normal.textColor   = C_TextPri;
            s.focused.textColor  = C_Cyan;
            s.normal.background  = null;
            s.focused.background = null;
            s.fontSize  = 10;
            s.alignment = TextAnchor.MiddleLeft;
            return s;
        }

        private GUIStyle DawTextStyle()
        {
            var s = new GUIStyle(EditorStyles.textField);
            s.normal.textColor   = C_TextPri;
            s.focused.textColor  = C_Cyan;
            s.normal.background  = null;
            s.focused.background = null;
            s.fontSize  = 10;
            return s;
        }

        private GUIStyle DawPopupStyle()
        {
            var s = new GUIStyle(EditorStyles.popup);
            s.normal.textColor  = C_TextPri;
            s.fontSize = 9;
            return s;
        }

        private GUIStyle DawMiniButtonStyle()
        {
            var s = new GUIStyle(EditorStyles.miniButton);
            s.normal.textColor = C_TextSec;
            s.fontSize = 9;
            return s;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Primitive draw helpers
        // ─────────────────────────────────────────────────────────────────────
        private static void DrawLabel(Rect r, string text, Color col, int size, bool bold)
        {
            var s = new GUIStyle
            {
                fontSize  = size,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                wordWrap  = true,
                clipping  = TextClipping.Clip
            };
            s.normal.textColor = col;
            GUI.Label(r, text, s);
        }

        private static void DrawCenteredLabel(Rect r, string text, Color col, int size, bool bold)
        {
            var s = new GUIStyle
            {
                fontSize  = size,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = TextAnchor.MiddleCenter
            };
            s.normal.textColor = col;
            GUI.Label(r, text, s);
        }

        private static void DrawInputBg(Rect r)
        {
            EditorGUI.DrawRect(r, C_Border);
            EditorGUI.DrawRect(new Rect(r.x + 1, r.y + 1, r.width - 2, r.height - 2), C_InputBg);
        }

        private static void DrawBorderBottom(Rect r, Color col)
            => EditorGUI.DrawRect(new Rect(r.x, r.yMax - 1, r.width, 1), col);

        private static void DrawBorderTop(Rect r, Color col)
            => EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), col);

        private static Color HC(string hex)
        {
            if (ColorUtility.TryParseHtmlString("#" + hex, out Color c)) return c;
            return Color.magenta;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Waveform mouse input
        // ─────────────────────────────────────────────────────────────────────
        private void HandleWaveformInput(Rect rect, float xS, float xE)
        {
            Event e = Event.current;

            if (e.type == EventType.MouseMove || e.type == EventType.Repaint)
            {
                bool wasS = hoverStart, wasE = hoverEnd;
                if (rect.Contains(e.mousePosition))
                {
                    hoverStart = Mathf.Abs(e.mousePosition.x - xS) <= HandleHit;
                    hoverEnd   = !hoverStart && Mathf.Abs(e.mousePosition.x - xE) <= HandleHit;
                    EditorGUIUtility.AddCursorRect(rect,
                        (hoverStart || hoverEnd) ? MouseCursor.SplitResizeLeftRight : MouseCursor.ArrowPlus);
                }
                else { hoverStart = hoverEnd = false; }
                if (wasS != hoverStart || wasE != hoverEnd) Repaint();
            }

            if (e.type == EventType.MouseDown && rect.Contains(e.mousePosition))
            {
                float t = TimeFromX(e.mousePosition.x, rect);
                if      (Mathf.Abs(e.mousePosition.x - xS) <= HandleHit) { dragMode = DragMode.Start;  anchorTime = endTime; }
                else if (Mathf.Abs(e.mousePosition.x - xE) <= HandleHit) { dragMode = DragMode.End;    anchorTime = startTime; }
                else { dragMode = DragMode.Region; anchorTime = t; startTime = t; endTime = t; }
                AudioPreviewPlayer.StopAll();
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseDrag && dragMode != DragMode.None)
            {
                float t = Mathf.Clamp(TimeFromX(e.mousePosition.x, rect), 0f, sourceClip.length);
                if      (dragMode == DragMode.Start)  startTime = Mathf.Clamp(t, 0f, endTime - 0.01f);
                else if (dragMode == DragMode.End)    endTime   = Mathf.Clamp(t, startTime + 0.01f, sourceClip.length);
                else { startTime = Mathf.Min(anchorTime, t); endTime = Mathf.Max(anchorTime, t); }
                if (endTime - startTime < 0.01f) endTime = Mathf.Min(sourceClip.length, startTime + 0.01f);
                e.Use(); Repaint();
            }
            else if (e.type == EventType.MouseUp && dragMode != DragMode.None)
            {
                dragMode = DragMode.None; e.Use();
            }
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Coordinate helpers
        // ─────────────────────────────────────────────────────────────────────
        private float TimeFromX(float x, Rect r)
            => Mathf.Clamp01(Mathf.InverseLerp(r.x, r.xMax, x)) * sourceClip.length;

        private float XFromTime(float t, Rect r)
            => Mathf.Lerp(r.x, r.xMax, sourceClip.length > 0f ? t / sourceClip.length : 0f);

        private string FormatTime(float t)
        {
            if (t < 60f) return $"{t:0.000}s";
            int m = (int)(t / 60f); return $"{m}:{t - m * 60f:00.000}";
        }

        private float NiceInterval(float len, float px, float minPx)
        {
            float raw = len / (px / minPx);
            float[] nice = { 0.01f, 0.025f, 0.05f, 0.1f, 0.25f, 0.5f, 1f, 2f, 5f, 10f, 30f, 60f };
            foreach (float v in nice) if (v >= raw) return v;
            return 60f;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Data loading
        // ─────────────────────────────────────────────────────────────────────
        private void LoadClipData()
        {
            if (waveformTex != null) { DestroyImmediate(waveformTex); waveformTex = null; }
            cachedSamples = null;
            if (sourceClip == null) return;

            channels  = sourceClip.channels;
            frequency = sourceClip.frequency;

            try
            {
                float[] buf = new float[sourceClip.samples * channels];
                if (sourceClip.GetData(buf, 0)) cachedSamples = buf;
            }
            catch (Exception ex) { Debug.LogWarning("[AudioCutter] " + ex.Message); }

            startTime  = 0f;
            endTime    = sourceClip.length;
            outputName = sourceClip.name + "_cut";

            string ap = AssetDatabase.GetAssetPath(sourceClip);
            if (!string.IsNullOrEmpty(ap))
            {
                string dir = System.IO.Path.GetDirectoryName(ap);
                if (!string.IsNullOrEmpty(dir)) outputFolder = dir.Replace("\\", "/");
            }

            if (cachedSamples != null)
                waveformTex = BuildWaveformTexture(cachedSamples, channels, WavTexW, WavTexH);
        }

        private Texture2D BuildWaveformTexture(float[] samples, int ch, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                hideFlags  = HideFlags.HideAndDontSave,
                filterMode = FilterMode.Bilinear
            };

            Color[] px  = new Color[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = C_WavBg;

            int   spc = samples.Length / ch;
            float spp = (float)spc / w;

            // Centre line
            int mid = h / 2;
            for (int x = 0; x < w; x++) px[mid * w + x] = new Color(C_WavPeak.r, C_WavPeak.g, C_WavPeak.b, 0.10f);

            for (int x = 0; x < w; x++)
            {
                int s0 = Mathf.FloorToInt(x * spp);
                int s1 = Mathf.Min(Mathf.FloorToInt((x + 1) * spp), spc);
                if (s1 <= s0) s1 = Mathf.Min(s0 + 1, spc);

                float vMin = 0, vMax = 0, rms = 0;
                int   cnt  = s1 - s0;
                for (int i = s0; i < s1; i++)
                {
                    float v = 0f;
                    for (int c = 0; c < ch; c++) v += samples[i * ch + c];
                    v /= ch;
                    if (v > vMax) vMax = v; if (v < vMin) vMin = v; rms += v * v;
                }
                rms = Mathf.Sqrt(rms / Mathf.Max(cnt, 1));

                int yMin  = Mathf.Clamp(Mathf.RoundToInt((vMin * 0.5f + 0.5f) * h), 0, h - 1);
                int yMax  = Mathf.Clamp(Mathf.RoundToInt((vMax * 0.5f + 0.5f) * h), 0, h - 1);
                int yRms0 = Mathf.Clamp(Mathf.RoundToInt((-rms * 0.5f + 0.5f) * h), 0, h - 1);
                int yRms1 = Mathf.Clamp(Mathf.RoundToInt(( rms * 0.5f + 0.5f) * h), 0, h - 1);
                if (yMax < yMin) { int t = yMin; yMin = yMax; yMax = t; }

                for (int y = yMin; y <= yMax; y++) px[y * w + x] = C_WavRms;
                for (int y = yRms0; y <= yRms1; y++) px[y * w + x] = C_WavPeak;
            }

            tex.SetPixels(px); tex.Apply(); return tex;
        }

        // ─────────────────────────────────────────────────────────────────────
        //  Playback / export
        // ─────────────────────────────────────────────────────────────────────
        private void PlaySelectionPreview()
        {
            float[] prev = AudioCutterCore.BuildPreviewSamples(
                cachedSamples, channels, frequency, startTime, endTime, opts);
            if (prev != null) AudioPreviewPlayer.PlayRaw(prev, channels, frequency);
        }

        private void DoExport()
        {
            bool ok = AudioCutterCore.ExtractAndSave(
                sourceClip, startTime, endTime,
                outputFolder, outputName.Trim(),
                opts,
                fileFormat, importComp, loadType, compQuality, overwrite,
                out string path, out string err);

            if (ok)
            {
                EditorUtility.DisplayDialog("Audio Cutter", "Exported:\n" + path, "OK");
                string np = path.Replace("\\", "/");
                if (np.StartsWith("Assets/"))
                {
                    var asset = AssetDatabase.LoadAssetAtPath<AudioClip>(np);
                    if (asset != null) EditorGUIUtility.PingObject(asset);
                }
            }
            else EditorUtility.DisplayDialog("Audio Cutter — Error", err, "OK");
        }
    }
}
