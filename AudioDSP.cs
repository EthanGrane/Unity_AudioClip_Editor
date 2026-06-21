using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// Pure DSP operations on interleaved float PCM buffers.
    /// All methods operate in-place or return a new buffer.
    /// No Unity audio subsystem calls — safe to run on any thread.
    /// </summary>
    internal static class AudioDSP
    {
        // ── Reverse ──────────────────────────────────────────────────────────

        /// <summary>
        /// Reverses the sample buffer in-place (frame-accurate, multi-channel).
        /// </summary>
        public static void Reverse(float[] samples, int channels)
        {
            int frames = samples.Length / channels;
            for (int i = 0; i < frames / 2; i++)
            {
                int j = frames - 1 - i;
                for (int c = 0; c < channels; c++)
                {
                    float tmp                  = samples[i * channels + c];
                    samples[i * channels + c]  = samples[j * channels + c];
                    samples[j * channels + c]  = tmp;
                }
            }
        }

        // ── Gain ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Applies a gain in dB in-place. Clamps output to [-1, 1].
        /// </summary>
        public static void ApplyGain(float[] samples, float gainDb)
        {
            if (Mathf.Approximately(gainDb, 0f)) return;

            float linear = Mathf.Pow(10f, gainDb / 20f);
            for (int i = 0; i < samples.Length; i++)
                samples[i] = Mathf.Clamp(samples[i] * linear, -1f, 1f);
        }

        // ── Time Stretch (OLA) ───────────────────────────────────────────────

        /// <summary>
        /// Time-stretches <paramref name="samples"/> by <paramref name="ratio"/>
        /// without changing pitch. Uses Overlap-Add (OLA) with a Hann window.
        ///
        /// ratio &lt; 1  →  shorter (speed up)
        /// ratio &gt; 1  →  longer  (slow down)
        /// Practical range: 0.5 – 2.0. Beyond that artefacts increase sharply.
        ///
        /// OLA is a managed-C# friendly algorithm — no FFT needed, O(N) per frame.
        /// Quality is good for non-tonal/percussive audio; for tonal (voice, pitched
        /// instruments) a phase-vocoder would be better but requires complex FFT code.
        /// </summary>
        public static float[] TimeStretch(float[] samples, int channels, int frequency, float ratio)
        {
            if (Mathf.Approximately(ratio, 1f)) return (float[])samples.Clone();

            ratio = Mathf.Clamp(ratio, 0.1f, 4f);

            int inFrames     = samples.Length / channels;
            int outFrames    = Mathf.RoundToInt(inFrames * ratio);
            float[] output   = new float[outFrames * channels];

            // Window size ~ 20 ms, hop ~ 10 ms (50% overlap)
            int windowFrames = Mathf.Max(64, Mathf.RoundToInt(frequency * 0.020f));
            int hopOut       = windowFrames / 2;
            int hopIn        = Mathf.RoundToInt(hopOut / ratio);
            hopIn            = Mathf.Max(1, hopIn);

            float[] window = HannWindow(windowFrames);
            float[] norm   = new float[outFrames]; // accumulate window weights for normalisation

            int inPos  = 0;
            int outPos = 0;

            while (outPos + windowFrames <= outFrames && inPos + windowFrames <= inFrames)
            {
                for (int i = 0; i < windowFrames; i++)
                {
                    float w = window[i];
                    for (int c = 0; c < channels; c++)
                    {
                        output[(outPos + i) * channels + c] +=
                            samples[(inPos + i) * channels + c] * w;
                    }
                    norm[outPos + i] += w;
                }

                inPos  += hopIn;
                outPos += hopOut;
            }

            // Normalise by accumulated window weights (avoids amplitude ripple)
            for (int i = 0; i < outFrames; i++)
            {
                float w = norm[i];
                if (w < 0.0001f) continue;
                for (int c = 0; c < channels; c++)
                    output[i * channels + c] /= w;
            }

            return output;
        }

        // ── Loop Crossfade ───────────────────────────────────────────────────

        /// <summary>
        /// Applies a crossfade at the loop point so the end of the clip blends
        /// smoothly into the beginning, eliminating clicks when looped.
        ///
        /// The crossfade is applied IN-PLACE:
        ///   - The last <paramref name="crossfadeSec"/> seconds are faded out and
        ///     mixed with the beginning (faded in), producing a blended tail.
        ///   - The beginning of the clip receives the same blend so the loop
        ///     point is seamless from both directions.
        ///
        /// The output length stays the same as the input.
        /// </summary>
        public static void LoopCrossfade(float[] samples, int channels, int frequency, float crossfadeSec)
        {
            if (crossfadeSec <= 0f || samples.Length == 0) return;

            int frames         = samples.Length / channels;
            int crossFrames    = Mathf.Min(Mathf.RoundToInt(crossfadeSec * frequency), frames / 2);
            if (crossFrames <= 1) return;

            // We'll work on a copy of the head so we can read the original while writing
            float[] head = new float[crossFrames * channels];
            System.Array.Copy(samples, 0, head, 0, crossFrames * channels);

            float[] tail = new float[crossFrames * channels];
            System.Array.Copy(samples, (frames - crossFrames) * channels, tail, 0, crossFrames * channels);

            for (int i = 0; i < crossFrames; i++)
            {
                // Cosine crossfade: tail fades out, head fades in
                float t       = (float)i / (crossFrames - 1);
                float gainOut = 0.5f + 0.5f * Mathf.Cos(t * Mathf.PI);   // 1 → 0
                float gainIn  = 0.5f - 0.5f * Mathf.Cos(t * Mathf.PI);   // 0 → 1

                for (int c = 0; c < channels; c++)
                {
                    // Blend into the start of the clip (head receives tail fade-out)
                    samples[i * channels + c] =
                        head[i * channels + c] * gainOut +
                        tail[i * channels + c] * gainIn;

                    // Blend into the end of the clip (tail receives head fade-in)
                    int tailIdx = (frames - crossFrames + i) * channels + c;
                    samples[tailIdx] =
                        tail[i * channels + c] * gainOut +
                        head[i * channels + c] * gainIn;
                }
            }
        }

        // ── Utility ──────────────────────────────────────────────────────────

        private static float[] HannWindow(int size)
        {
            float[] w = new float[size];
            for (int i = 0; i < size; i++)
                w[i] = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * i / (size - 1)));
            return w;
        }
    }
}
