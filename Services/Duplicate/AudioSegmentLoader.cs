using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CueForge.Services.Duplicate;

/// <summary>
/// Carrega uma janela distribuída pela duração da faixa, convertendo para mono.
/// Mantém a taxa de amostragem original — SoundFingerprinting reamostra internamente para 5512 Hz.
/// </summary>
public sealed class AudioSegmentLoader : IAudioSegmentLoader
{
    public double GetDurationSeconds(string filePath)
    {
        if (!File.Exists(filePath)) return 0;
        try
        {
            using var reader = new AudioFileReader(filePath);
            return reader.TotalTime.TotalSeconds;
        }
        catch { return 0; }
    }

    public AudioSegment? Load(string filePath, int skipSeconds = 90, int takeSeconds = 30)
    {
        if (!File.Exists(filePath)) return null;

        try
        {
            using var reader = new AudioFileReader(filePath);
            var channels = reader.WaveFormat.Channels;
            var sampleRate = reader.WaveFormat.SampleRate;

            if (reader.TotalTime.TotalSeconds < 2) return null;

            if (channels <= 0) return null;
            if (channels > 2)
                return null;

            ISampleProvider provider = reader;
            if (channels > 1)
                provider = new StereoToMonoSampleProvider(reader) { LeftVolume = 0.5f, RightVolume = 0.5f };

            var effectiveSampleRate = provider.WaveFormat.SampleRate;

            // Evita depender sempre do mesmo trecho aos 90 s. Em faixas curtas,
            // a janela cobre o áudio disponível; em longas, fica centralizada
            // no meio para tolerar intros/outros e cortes curtos.
            var requestedStart = Math.Clamp(skipSeconds, 0, Math.Max(0, reader.TotalTime.TotalSeconds - 1));
            var availableSeconds = Math.Max(0, reader.TotalTime.TotalSeconds - requestedStart);
            var windowSeconds = Math.Min(takeSeconds, availableSeconds);
            if (windowSeconds <= 0) return null;
            var startSeconds = requestedStart;

            if (startSeconds > 0)
            {
                try { reader.CurrentTime = TimeSpan.FromSeconds(startSeconds); }
                catch { /* fallback: leitura sequencial será feita */ }
            }

            int samplesToRead = Math.Max(1, (int)(effectiveSampleRate * windowSeconds));
            var buffer = new float[samplesToRead];
            int totalRead = 0;
            while (totalRead < samplesToRead)
            {
                int read = provider.Read(buffer, totalRead, samplesToRead - totalRead);
                if (read == 0) break;
                totalRead += read;
            }

            if (totalRead == 0) return null;

            if (totalRead < samplesToRead)
                Array.Resize(ref buffer, totalRead);

            return new AudioSegment { Samples = buffer, SampleRate = effectiveSampleRate };
        }
        catch
        {
            return null;
        }
    }
}
