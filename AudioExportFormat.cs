namespace Prickleback.AudioCutter
{
    // ── Output file container format ─────────────────────────────────────────

    /// <summary>
    /// The raw file written to disk. All options are lossless PCM containers —
    /// lossy compression (OGG, MP3) is applied by Unity's AudioImporter after
    /// import, not at the file-write stage, because managed C# has no access to
    /// OGG/MP3 native encoders without a third-party plugin.
    /// </summary>
    internal enum OutputFileFormat
    {
        Wav16   = 0,   // 16-bit signed PCM   — universal, smallest lossless file
        Wav32   = 1,   // 32-bit float PCM    — full precision, DAW-friendly
        Aiff16  = 2,   // 16-bit signed AIFF  — macOS / Logic default
    }

    // ── Unity import (in-engine) compression ────────────────────────────────

    /// <summary>
    /// Maps to Unity's AudioCompressionFormat but with curated display names
    /// so the UI can show "(Recommended)" labels without touching the real enum.
    /// </summary>
    internal enum ImportCompression
    {
        Vorbis  = 0,   // OGG Vorbis — best size/quality for music & long SFX
        PCM     = 1,   // Uncompressed 16-bit — best for very short SFX
        ADPCM   = 2,   // 3.5x smaller than PCM, fast decode — good for many SFX
        MP3     = 3,   // MP3 — avoid if Vorbis is available; kept for mobile legacy
    }

    internal static class ExportFormatInfo
    {
        // Display labels shown in the IMGUI popup
        public static readonly string[] FileFormatLabels =
        {
            "WAV 16-bit PCM  (Recommended)",
            "WAV 32-bit Float",
            "AIFF 16-bit PCM",
        };

        public static readonly string[] ImportCompressionLabels =
        {
            "Vorbis / OGG  (Recommended — music & long SFX)",
            "PCM Uncompressed  (Recommended — short SFX)",
            "ADPCM  (good balance for many SFX)",
            "MP3  (legacy mobile; prefer Vorbis)",
        };

        // Extension for each OutputFileFormat
        public static string Extension(OutputFileFormat fmt) => fmt switch
        {
            OutputFileFormat.Wav16  => ".wav",
            OutputFileFormat.Wav32  => ".wav",
            OutputFileFormat.Aiff16 => ".aiff",
            _                       => ".wav"
        };

        // Maps ImportCompression → Unity's AudioCompressionFormat
        public static UnityEngine.AudioCompressionFormat ToUnityFormat(ImportCompression c) => c switch
        {
            ImportCompression.Vorbis => UnityEngine.AudioCompressionFormat.Vorbis,
            ImportCompression.PCM    => UnityEngine.AudioCompressionFormat.PCM,
            ImportCompression.ADPCM  => UnityEngine.AudioCompressionFormat.ADPCM,
            ImportCompression.MP3    => UnityEngine.AudioCompressionFormat.MP3,
            _                        => UnityEngine.AudioCompressionFormat.Vorbis
        };

        // Human-readable description shown as a HelpBox hint
        public static string FormatHint(OutputFileFormat fmt, ImportCompression imp)
        {
            string file = fmt switch
            {
                OutputFileFormat.Wav16  => "WAV 16-bit: universal, lossless, ~10 MB/min stereo 44k.",
                OutputFileFormat.Wav32  => "WAV 32-bit float: full precision for DAW round-trips. Twice the size of 16-bit.",
                OutputFileFormat.Aiff16 => "AIFF 16-bit: identical quality to WAV 16-bit, preferred on macOS / Logic.",
                _                       => ""
            };
            string unity = imp switch
            {
                ImportCompression.Vorbis => "Unity will encode to OGG Vorbis on import — great size/quality ratio.",
                ImportCompression.PCM    => "Unity keeps PCM in the build — zero decode overhead, ideal for short blips.",
                ImportCompression.ADPCM  => "Unity encodes to ADPCM — ~3.5× smaller than PCM, minimal quality loss.",
                ImportCompression.MP3    => "Unity encodes to MP3. Use only for mobile targets that lack Vorbis support.",
                _                        => ""
            };
            return file + "\n" + unity;
        }
    }
}
