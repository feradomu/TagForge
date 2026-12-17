using SoundFingerprinting;
using SoundFingerprinting.Audio;
using SoundFingerprinting.Builder;
using SoundFingerprinting.Data;
using SoundFingerprinting.InMemory;
using SoundFingerprinting.Query;

namespace CueForge.Services.Duplicate;

/// <summary>
/// Gerencia índice LSH em memória via SoundFingerprinting 8.12.0.
/// Gera fingerprints a partir de AudioSegment (float[] mono) e consulta o modelo.
/// Persistência SQLite adiada — InMemoryModelService é O(n) similar ao baseline e suficiente para <10k faixas.
/// </summary>
public sealed class FingerprintIndexService : IFingerprintIndexService
{
    private readonly IModelService _modelService;
    private readonly IAudioService _audioService;

    public FingerprintIndexService()
    {
        _modelService = new InMemoryModelService();
        _audioService = new SoundFingerprintingAudioService();
    }

    // Construtor para testes com fake
    public FingerprintIndexService(IModelService modelService, IAudioService audioService)
    {
        _modelService = modelService;
        _audioService = audioService;
    }

    public int Count => _modelService.GetTrackIds().Count();

    public void Clear()
    {
        foreach (var id in _modelService.GetTrackIds().ToArray())
            _modelService.DeleteTrack(id);
    }

    public async Task AddTrackAsync(string trackId, AudioSegment audio, CancellationToken ct = default)
    {
        if (audio.IsEmpty) return;
        var avHashes = await BuildHashesAsync(audio, trackId, ct);
        if (avHashes.IsEmpty) return;
        var trackInfo = new TrackInfo(trackId, string.Empty, string.Empty, MediaType.Audio);
        _modelService.Insert(trackInfo, avHashes);
    }

    public async Task<AVQueryResult> QueryAsync(AudioSegment audio, CancellationToken ct = default)
    {
        if (audio.IsEmpty) return AVQueryResult.Empty(AVHashes.Empty);
        var avHashes = await BuildHashesAsync(audio, "query", ct);
        if (avHashes.IsEmpty) return AVQueryResult.Empty(avHashes);

        var result = await QueryCommandBuilder.Instance
            .BuildQueryCommand()
            .From(avHashes)
            .UsingServices(_modelService)
            .Query();

        return result;
    }

    private const int TargetSampleRate = 5512;

    private Task<AVHashes> BuildHashesAsync(AudioSegment audio, string origin, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var samples = audio.SampleRate == TargetSampleRate ? audio.Samples : Resample(audio.Samples, audio.SampleRate, TargetSampleRate);
        var audioSamples = new AudioSamples(samples, origin, TargetSampleRate);
        return FingerprintCommandBuilder.Instance
            .BuildFingerprintCommand()
            .From(audioSamples)
            .UsingServices(_audioService)
            .Hash();
    }

    private static float[] Resample(float[] input, int fromRate, int toRate)
    {
        if (fromRate == toRate) return input;
        double ratio = (double)fromRate / toRate;
        int newLen = (int)(input.Length / ratio);
        if (newLen <= 0) return Array.Empty<float>();
        var output = new float[newLen];
        for (int i = 0; i < newLen; i++)
        {
            double src = i * ratio;
            int lo = (int)src;
            int hi = Math.Min(lo + 1, input.Length - 1);
            double frac = src - lo;
            output[i] = (float)(input[lo] * (1 - frac) + input[hi] * frac);
        }
        return output;
    }
}
