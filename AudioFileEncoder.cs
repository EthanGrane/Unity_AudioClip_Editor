using System.IO;
using UnityEngine;

namespace Prickleback.AudioCutter
{
    /// <summary>
    /// Encodes interleaved float PCM samples to various lossless file formats.
    /// All formats written here are raw PCM containers — no lossy compression.
    /// Lossy compression (Vorbis / MP3) is handled by Unity's AudioImporter.
    /// </summary>
    internal static class AudioFileEncoder
    {
        /// <summary>Encodes samples to the requested file format and returns the bytes.</summary>
        public static byte[] Encode(float[] samples, int channels, int frequency, OutputFileFormat fmt)
        {
            return fmt switch
            {
                OutputFileFormat.Wav16  => EncodeWav16(samples, channels, frequency),
                OutputFileFormat.Wav32  => EncodeWav32(samples, channels, frequency),
                OutputFileFormat.Aiff16 => EncodeAiff16(samples, channels, frequency),
                _                       => EncodeWav16(samples, channels, frequency)
            };
        }

        // ── WAV 16-bit PCM ───────────────────────────────────────────────────
        // Standard RIFF/WAVE, AudioFormat = 1 (PCM), 16-bit little-endian.

        private static byte[] EncodeWav16(float[] samples, int channels, int frequency)
        {
            const int bitDepth = 16;
            int dataSize  = samples.Length * (bitDepth / 8);
            int chunkSize = 36 + dataSize;

            using var ms = new MemoryStream(44 + dataSize);

            WriteAscii(ms, "RIFF");
            WriteI32LE(ms, chunkSize);
            WriteAscii(ms, "WAVE");

            WriteAscii(ms, "fmt ");
            WriteI32LE(ms, 16);                          // subchunk size
            WriteI16LE(ms, 1);                           // PCM
            WriteI16LE(ms, (short)channels);
            WriteI32LE(ms, frequency);
            WriteI32LE(ms, frequency * channels * (bitDepth / 8));  // byte rate
            WriteI16LE(ms, (short)(channels * (bitDepth / 8)));      // block align
            WriteI16LE(ms, bitDepth);

            WriteAscii(ms, "data");
            WriteI32LE(ms, dataSize);

            byte[] pcm = new byte[dataSize];
            int offset = 0;
            foreach (float s in samples)
            {
                short v = (short)Mathf.Clamp(Mathf.RoundToInt(s * short.MaxValue),
                                             short.MinValue, short.MaxValue);
                pcm[offset++] = (byte)(v & 0xFF);
                pcm[offset++] = (byte)((v >> 8) & 0xFF);
            }
            ms.Write(pcm, 0, pcm.Length);
            return ms.ToArray();
        }

        // ── WAV 32-bit float ─────────────────────────────────────────────────
        // RIFF/WAVE, AudioFormat = 3 (IEEE_FLOAT), 32-bit little-endian.
        // No dithering — full float precision preserved.

        private static byte[] EncodeWav32(float[] samples, int channels, int frequency)
        {
            const int bitDepth = 32;
            int dataSize  = samples.Length * (bitDepth / 8);
            int chunkSize = 36 + dataSize;

            using var ms = new MemoryStream(44 + dataSize);

            WriteAscii(ms, "RIFF");
            WriteI32LE(ms, chunkSize);
            WriteAscii(ms, "WAVE");

            WriteAscii(ms, "fmt ");
            WriteI32LE(ms, 16);
            WriteI16LE(ms, 3);                           // IEEE_FLOAT
            WriteI16LE(ms, (short)channels);
            WriteI32LE(ms, frequency);
            WriteI32LE(ms, frequency * channels * (bitDepth / 8));
            WriteI16LE(ms, (short)(channels * (bitDepth / 8)));
            WriteI16LE(ms, bitDepth);

            WriteAscii(ms, "data");
            WriteI32LE(ms, dataSize);

            byte[] raw = new byte[dataSize];
            int offset = 0;
            foreach (float s in samples)
            {
                byte[] fb = System.BitConverter.GetBytes(s);
                raw[offset++] = fb[0];
                raw[offset++] = fb[1];
                raw[offset++] = fb[2];
                raw[offset++] = fb[3];
            }
            ms.Write(raw, 0, raw.Length);
            return ms.ToArray();
        }

        // ── AIFF 16-bit PCM ──────────────────────────────────────────────────
        // Apple AIFF-C is overkill; plain AIFF with PCM is universally supported.
        // All multi-byte integers in AIFF are BIG-endian.

        private static byte[] EncodeAiff16(float[] samples, int channels, int frequency)
        {
            int sampleFrames = samples.Length / channels;
            int dataSize     = samples.Length * 2;           // 16-bit = 2 bytes per sample

            using var ms = new MemoryStream();

            // FORM chunk
            WriteAscii(ms, "FORM");
            WriteI32BE(ms, 4 + 26 + 8 + 8 + dataSize);     // form chunk size (excl. 8-byte header)
            WriteAscii(ms, "AIFF");

            // COMM chunk
            WriteAscii(ms, "COMM");
            WriteI32BE(ms, 18);                              // COMM data size (fixed for AIFF)
            WriteI16BE(ms, (short)channels);
            WriteI32BE(ms, sampleFrames);
            WriteI16BE(ms, 16);                              // bits per sample
            WriteExtended(ms, frequency);                    // 80-bit IEEE 754 extended

            // SSND chunk
            WriteAscii(ms, "SSND");
            WriteI32BE(ms, dataSize + 8);                    // data size + 8-byte offset/blocksize
            WriteI32BE(ms, 0);                               // offset
            WriteI32BE(ms, 0);                               // block size

            // PCM samples — big-endian 16-bit
            byte[] pcm = new byte[dataSize];
            int offset = 0;
            foreach (float s in samples)
            {
                short v = (short)Mathf.Clamp(Mathf.RoundToInt(s * short.MaxValue),
                                             short.MinValue, short.MaxValue);
                pcm[offset++] = (byte)((v >> 8) & 0xFF);   // big-endian: MSB first
                pcm[offset++] = (byte)(v & 0xFF);
            }
            ms.Write(pcm, 0, pcm.Length);
            return ms.ToArray();
        }

        // ── Low-level write helpers ──────────────────────────────────────────

        private static void WriteAscii(Stream s, string t)
        {
            foreach (char c in t) s.WriteByte((byte)c);
        }

        private static void WriteI32LE(Stream s, int v)
            => s.Write(System.BitConverter.GetBytes(v), 0, 4);

        private static void WriteI16LE(Stream s, short v)
            => s.Write(System.BitConverter.GetBytes(v), 0, 2);

        private static void WriteI32BE(Stream s, int v)
        {
            s.WriteByte((byte)((v >> 24) & 0xFF));
            s.WriteByte((byte)((v >> 16) & 0xFF));
            s.WriteByte((byte)((v >>  8) & 0xFF));
            s.WriteByte((byte)( v        & 0xFF));
        }

        private static void WriteI16BE(Stream s, short v)
        {
            s.WriteByte((byte)((v >> 8) & 0xFF));
            s.WriteByte((byte)( v       & 0xFF));
        }

        /// <summary>
        /// Writes a sample rate as an 80-bit IEEE 754 extended precision float
        /// (big-endian), as required by the AIFF COMM chunk.
        /// </summary>
        private static void WriteExtended(Stream s, int sampleRate)
        {
            // We only need to encode integer values ≤ 192000, so this simplified
            // path is safe. Full IEEE 754 extended is only needed for fractional rates.
            long   value  = sampleRate;
            ushort exp    = 0x401E;   // biased exponent for range 32768–65535
            ulong  mant   = 0;

            if (value > 0)
            {
                // Normalise to [0.5, 1.0) * 2^exp convention used by 80-bit extended
                exp  = 16382 + 1;
                mant = (ulong)value << (63 - (int)System.Math.Log(value, 2));
                // Adjust exponent to actual bit width
                int bits = 0;
                long tmp = value;
                while (tmp > 0) { tmp >>= 1; bits++; }
                exp = (ushort)(16382 + bits);
                mant = (ulong)value << (64 - bits);
            }

            // Write 10 bytes: 2-byte exponent (sign=0) + 8-byte mantissa, big-endian
            s.WriteByte((byte)((exp >> 8) & 0xFF));
            s.WriteByte((byte)( exp       & 0xFF));
            for (int i = 7; i >= 0; i--)
                s.WriteByte((byte)((mant >> (i * 8)) & 0xFF));
        }
    }
}
