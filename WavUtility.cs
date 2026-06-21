using System.IO;
using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// Encodes interleaved PCM float samples (range −1 to +1) into a standard
    /// 16-bit RIFF/WAVE byte array.  Unity does not ship a built-in WAV encoder,
    /// so we build the header and sample data manually per the WAVE spec.
    /// </summary>
    internal static class WavUtility
    {
        private const int BitDepth = 16;

        public static byte[] FromFloatArray(float[] samples, int channels, int frequency)
        {
            int subchunk2Size = samples.Length * (BitDepth / 8);
            int chunkSize     = 36 + subchunk2Size;

            using (var stream = new MemoryStream(44 + subchunk2Size))
            {
                // ── RIFF header ──────────────────────────────────────────────
                WriteAscii(stream, "RIFF");
                WriteInt32(stream, chunkSize);
                WriteAscii(stream, "WAVE");

                // ── fmt subchunk ─────────────────────────────────────────────
                WriteAscii(stream, "fmt ");
                WriteInt32(stream, 16);               // subchunk size for PCM
                WriteInt16(stream, 1);                // AudioFormat = 1 (PCM)
                WriteInt16(stream, (short)channels);
                WriteInt32(stream, frequency);

                int   byteRate   = frequency * channels * (BitDepth / 8);
                short blockAlign = (short)(channels * (BitDepth / 8));
                WriteInt32(stream, byteRate);
                WriteInt16(stream, blockAlign);
                WriteInt16(stream, BitDepth);

                // ── data subchunk ────────────────────────────────────────────
                WriteAscii(stream, "data");
                WriteInt32(stream, subchunk2Size);

                // Convert float → int16 little-endian
                byte[] pcm    = new byte[subchunk2Size];
                int    offset = 0;
                for (int i = 0; i < samples.Length; i++)
                {
                    short v = (short)Mathf.Clamp(
                        Mathf.RoundToInt(samples[i] * short.MaxValue),
                        short.MinValue, short.MaxValue);

                    pcm[offset++] = (byte)(v        & 0xFF);
                    pcm[offset++] = (byte)((v >> 8) & 0xFF);
                }

                stream.Write(pcm, 0, pcm.Length);
                return stream.ToArray();
            }
        }

        // ── Write helpers ────────────────────────────────────────────────────

        private static void WriteAscii(Stream s, string text)
        {
            foreach (char c in text) s.WriteByte((byte)c);
        }

        private static void WriteInt32(Stream s, int value)
            => s.Write(System.BitConverter.GetBytes(value), 0, 4);

        private static void WriteInt16(Stream s, short value)
            => s.Write(System.BitConverter.GetBytes(value), 0, 2);
    }
}
