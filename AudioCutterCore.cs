using System.IO;
using UnityEditor;
using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// All user-configurable DSP options for a single export or preview operation.
    /// </summary>
    internal struct ProcessingOptions
    {
        public float FadeInSeconds;
        public float FadeOutSeconds;
        public bool  Normalize;
        public float GainDb;           // 0 = no change
        public bool  Reverse;
        public bool  TimeStretchEnabled;
        public float TimeStretchRatio; // 1.0 = no change
        public bool  LoopCrossfadeEnabled;
        public float LoopCrossfadeSec;

        public static ProcessingOptions Default => new ProcessingOptions
        {
            TimeStretchRatio = 1f,
        };
    }

    /// <summary>
    /// Core logic for trimming, processing, and saving AudioClips.
    /// </summary>
    internal static class AudioCutterCore
    {
        // ── Public API ───────────────────────────────────────────────────────

        public static bool ExtractAndSave(
            AudioClip          clip,
            float              startTime,
            float              endTime,
            string             folder,
            string             fileName,
            ProcessingOptions  opts,
            OutputFileFormat   fileFormat,
            ImportCompression  importCompression,
            AudioClipLoadType  loadType,
            float              compressionQuality,
            bool               overwrite,
            out string         resultPath,
            out string         error)
        {
            resultPath = null;
            error      = null;

            if (clip == null)                 { error = "No AudioClip assigned.";           return false; }
            if (endTime - startTime < 0.001f) { error = "Selection is too short (< 1 ms)."; return false; }

            startTime = Mathf.Clamp(startTime, 0f, clip.length);
            endTime   = Mathf.Clamp(endTime,   0f, clip.length);

            int     ch   = clip.channels;
            int     freq = clip.frequency;
            float[] all  = new float[clip.samples * ch];

            try
            {
                if (!clip.GetData(all, 0))
                {
                    error = "Unity could not supply clip data (GetData returned false).\n" +
                            "Change Import Settings → Load Type to \"Decompress On Load\".";
                    return false;
                }
            }
            catch (System.Exception ex) { error = "Error reading clip: " + ex.Message; return false; }

            float[] processed = ProcessSamples(all, ch, freq, startTime, endTime, opts);

            byte[] encoded = AudioFileEncoder.Encode(processed, ch, freq, fileFormat);

            if (string.IsNullOrEmpty(folder)) folder = "Assets";
            try   { if (!Directory.Exists(folder)) Directory.CreateDirectory(folder); }
            catch (System.Exception ex) { error = "Could not create folder: " + ex.Message; return false; }

            string ext      = ExportFormatInfo.Extension(fileFormat);
            string safeName = string.IsNullOrEmpty(fileName) ? clip.name + "_cut" : fileName;
            string path     = GetFilePath(folder, safeName, ext, overwrite);

            try   { File.WriteAllBytes(path, encoded); }
            catch (System.Exception ex) { error = "Error writing file: " + ex.Message; return false; }

            string assetPath = path.Replace("\\", "/");
            if (assetPath.StartsWith("Assets/"))
            {
                AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceSynchronousImport);
                ApplyImporterSettings(assetPath, importCompression, loadType, compressionQuality);
                AssetDatabase.Refresh();
            }

            resultPath = path;
            return true;
        }

        /// <summary>Returns processed PCM samples ready for preview playback.</summary>
        public static float[] BuildPreviewSamples(
            float[]           allSamples,
            int               channels,
            int               frequency,
            float             startTime,
            float             endTime,
            ProcessingOptions opts)
        {
            if (allSamples == null) return null;
            float[] result = ProcessSamples(allSamples, channels, frequency, startTime, endTime, opts);
            return result.Length == 0 ? null : result;
        }

        // ── DSP pipeline ─────────────────────────────────────────────────────

        private static float[] ProcessSamples(
            float[]           all,
            int               ch,
            int               freq,
            float             startTime,
            float             endTime,
            ProcessingOptions opts)
        {
            // 1. Extract selection
            float[] buf = ExtractRange(all, ch, freq, startTime, endTime);
            if (buf.Length == 0) return buf;

            // 2. Reverse (before other processing so fades apply to reversed audio)
            if (opts.Reverse)
                AudioDSP.Reverse(buf, ch);

            // 3. Time stretch (changes buffer length — do before fades)
            if (opts.TimeStretchEnabled && !Mathf.Approximately(opts.TimeStretchRatio, 1f))
                buf = AudioDSP.TimeStretch(buf, ch, freq, opts.TimeStretchRatio);

            // 4. Fades
            ApplyFade(buf, ch, freq, opts.FadeInSeconds,  fadeIn: true);
            ApplyFade(buf, ch, freq, opts.FadeOutSeconds, fadeIn: false);

            // 5. Loop crossfade (after fades so the blend region is already shaped)
            if (opts.LoopCrossfadeEnabled && opts.LoopCrossfadeSec > 0f)
                AudioDSP.LoopCrossfade(buf, ch, freq, opts.LoopCrossfadeSec);

            // 6. Gain
            if (!Mathf.Approximately(opts.GainDb, 0f))
                AudioDSP.ApplyGain(buf, opts.GainDb);

            // 7. Normalize (last — captures all previous changes)
            if (opts.Normalize)
                Normalize(buf);

            return buf;
        }

        // ── DSP helpers ──────────────────────────────────────────────────────

        private static float[] ExtractRange(float[] all, int ch, int freq, float t0, float t1)
        {
            int total = all.Length / ch;
            int s0    = Mathf.Clamp(Mathf.RoundToInt(t0 * freq), 0, total - 1);
            int s1    = Mathf.Clamp(Mathf.RoundToInt(t1 * freq), s0 + 1, total);
            int count = s1 - s0;
            float[] result = new float[count * ch];
            System.Array.Copy(all, s0 * ch, result, 0, count * ch);
            return result;
        }

        private static void ApplyFade(float[] samples, int ch, int freq, float sec, bool fadeIn)
        {
            if (sec <= 0f || samples.Length == 0) return;
            int perCh  = samples.Length / ch;
            int fadeN  = Mathf.Min(Mathf.RoundToInt(sec * freq), perCh);
            if (fadeN <= 0) return;

            for (int i = 0; i < fadeN; i++)
            {
                float t    = (float)i / fadeN;
                float gain = fadeIn
                    ? 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI)
                    : 0.5f + 0.5f * Mathf.Cos(t * Mathf.PI);
                int idx = fadeIn ? i : (perCh - fadeN + i);
                for (int c = 0; c < ch; c++)
                    samples[idx * ch + c] *= gain;
            }
        }

        private static void Normalize(float[] samples)
        {
            float peak = 0f;
            foreach (float s in samples) { float a = Mathf.Abs(s); if (a > peak) peak = a; }
            if (peak <= 0.0001f) return;
            float scale = 0.99f / peak;
            for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
        }

        // ── Importer ─────────────────────────────────────────────────────────

        private static void ApplyImporterSettings(
            string assetPath, ImportCompression imp, AudioClipLoadType loadType, float quality)
        {
            var importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
            if (importer == null) return;
            var s = importer.defaultSampleSettings;
            s.loadType          = loadType;
            s.compressionFormat = ExportFormatInfo.ToUnityFormat(imp);
            s.quality           = Mathf.Clamp01(quality / 100f);
            importer.defaultSampleSettings = s;
            importer.SaveAndReimport();
        }

        // ── File utility ──────────────────────────────────────────────────────

        private static string GetFilePath(string folder, string name, string ext, bool overwrite)
        {
            string path = Path.Combine(folder, name + ext).Replace("\\", "/");
            if (overwrite || !File.Exists(path)) return path;
            int n = 1;
            string c;
            do { c = Path.Combine(folder, $"{name}_{n}{ext}").Replace("\\", "/"); n++; }
            while (File.Exists(c));
            return c;
        }
    }
}
