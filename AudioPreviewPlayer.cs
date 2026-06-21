using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// Plays AudioClips inside the Unity Editor (Edit Mode).
    ///
    /// AudioUtil.PlayClip / PlayPreviewClip require the clip to be a real Unity asset
    /// (i.e. loaded from disk via AssetDatabase).  Clips created purely in memory with
    /// AudioClip.Create + SetData are silently ignored by the native audio scheduler.
    ///
    /// Strategy:
    ///   1. Write a temporary WAV to Assets/AudioCutter_Preview_TEMP.wav.
    ///   2. Force-import it so Unity registers it as a proper asset.
    ///   3. Load the asset back and pass it to AudioUtil.
    ///   4. Delete the temp file when StopAll() is called or the next Play() starts.
    ///
    /// This costs one disk round-trip per preview (~few ms for short clips) but is the
    /// only approach that works reliably across Unity 2021–2022+ without writing native
    /// plugin code.
    /// </summary>
    internal static class AudioPreviewPlayer
    {
        private const string TempAssetPath = "Assets/AudioCutter_Preview_TEMP.wav";

        private static MethodInfo s_playMethod;
        private static MethodInfo s_stopMethod;
        private static bool       s_resolved;

        // ── Reflection resolve ───────────────────────────────────────────────

        private static void Resolve()
        {
            if (s_resolved) return;
            s_resolved = true;

            System.Type util = typeof(AudioImporter).Assembly
                                                    .GetType("UnityEditor.AudioUtil");
            if (util == null) return;

            const BindingFlags flags = BindingFlags.Static | BindingFlags.Public;

            // Scan all public static methods — pick the best Play overload
            // (first param AudioClip, prefer 3-arg over 2-arg)
            MethodInfo best2 = null, best3 = null;
            foreach (MethodInfo m in util.GetMethods(flags))
            {
                if (!m.Name.Contains("Play")) continue;
                var p = m.GetParameters();
                if (p.Length < 1 || p[0].ParameterType != typeof(AudioClip)) continue;
                if (p.Length >= 3 && best3 == null) best3 = m;
                else if (p.Length == 2 && best2 == null) best2 = m;
            }
            s_playMethod = best3 ?? best2;

            // Pick the best Stop overload (parameterless, name has Stop + All/Preview/Clip)
            foreach (MethodInfo m in util.GetMethods(flags))
            {
                if (m.GetParameters().Length != 0) continue;
                string n = m.Name;
                if (n.Contains("Stop") && (n.Contains("All") || n.Contains("Preview") || n.Contains("Clip")))
                { s_stopMethod = m; break; }
            }

            Debug.Log($"[AudioCutter] AudioUtil.Play → {s_playMethod?.Name ?? "NOT FOUND"}  " +
                      $"Stop → {s_stopMethod?.Name ?? "NOT FOUND"}");
        }

        public static bool IsAvailable
        {
            get { Resolve(); return s_playMethod != null && s_stopMethod != null; }
        }

        // ── Public API ───────────────────────────────────────────────────────

        /// <summary>
        /// Plays <paramref name="rawSamples"/> as a preview.
        /// Writes a temp WAV asset, imports it, then plays via AudioUtil.
        /// </summary>
        public static void PlayRaw(float[] rawSamples, int channels, int frequency)
        {
            Resolve();
            if (s_playMethod == null)
            {
                Debug.LogWarning("[AudioCutter] No AudioUtil play method found — cannot preview.");
                return;
            }

            // 1. Stop + clean up any existing temp
            InvokeStop();
            DeleteTempAsset();

            // 2. Write WAV
            byte[] wav = WavUtility.FromFloatArray(rawSamples, channels, frequency);
            File.WriteAllBytes(TempAssetPath, wav);

            // 3. Import synchronously with Decompress On Load so GetData works immediately
            AssetDatabase.ImportAsset(TempAssetPath, ImportAssetOptions.ForceSynchronousImport);

            var importer = AssetImporter.GetAtPath(TempAssetPath) as AudioImporter;
            if (importer != null)
            {
                var settings = importer.defaultSampleSettings;
                settings.loadType          = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
            }

            // 4. Load the asset
            AudioClip clip = AssetDatabase.LoadAssetAtPath<AudioClip>(TempAssetPath);
            if (clip == null)
            {
                Debug.LogWarning("[AudioCutter] Temp asset import failed — cannot preview.");
                return;
            }

            // 5. Play via AudioUtil
            try
            {
                int paramCount = s_playMethod.GetParameters().Length;
                object[] args  = paramCount >= 3
                    ? new object[] { clip, 0, false }
                    : new object[] { clip, 0 };
                s_playMethod.Invoke(null, args);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[AudioCutter] PlayClip failed: " + ex.Message);
            }
        }

        /// <summary>Plays an existing AudioClip asset directly (for "Play Full Clip").</summary>
        public static void Play(AudioClip clip)
        {
            Resolve();
            if (s_playMethod == null || clip == null) return;
            InvokeStop();
            try
            {
                int paramCount = s_playMethod.GetParameters().Length;
                object[] args  = paramCount >= 3
                    ? new object[] { clip, 0, false }
                    : new object[] { clip, 0 };
                s_playMethod.Invoke(null, args);
            }
            catch (System.Exception ex)
            {
                Debug.LogWarning("[AudioCutter] Play failed: " + ex.Message);
            }
        }

        public static void StopAll()
        {
            Resolve();
            InvokeStop();
            DeleteTempAsset();
        }

        // ── Internals ────────────────────────────────────────────────────────

        private static void InvokeStop()
        {
            if (s_stopMethod == null) return;
            try { s_stopMethod.Invoke(null, null); }
            catch { /* best effort */ }
        }

        private static void DeleteTempAsset()
        {
            if (File.Exists(TempAssetPath))
            {
                AssetDatabase.DeleteAsset(TempAssetPath);
                string meta = TempAssetPath + ".meta";
                if (File.Exists(meta)) File.Delete(meta);
            }
        }
    }
}
