using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace CueForge.Services;

public sealed class ClapEmbeddingService : IAsyncDisposable
{
    private const string ModelId = "Xenova/clap-htsat-unfused/audio-quantized";
    private const int SampleRate = 48_000;
    private const int SampleSeconds = 10;
    private readonly string _modelPath;
    private readonly string _cacheFolder;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private InferenceSession? _session;
    private int _disposeState;

    public ClapEmbeddingService(string? applicationFolder = null, string? cacheFolder = null)
    {
        applicationFolder ??= AppContext.BaseDirectory;
        _modelPath = Path.Combine(applicationFolder, "Tools", "Clap", "models", "Xenova", "clap-htsat-unfused", "onnx", "audio_model_quantized.onnx");
        _cacheFolder = cacheFolder ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "BaseTagForge", "clap-cache");
    }

    public async Task<ClapEmbeddingResult> EmbedAsync(string filePath, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposeState) != 0, this);
        if (!File.Exists(filePath)) throw new FileNotFoundException("Arquivo de áudio não encontrado.", filePath);
        var cached = TryReadCache(filePath);
        if (cached is not null) return new ClapEmbeddingResult(cached, true, ModelId);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            EnsureSession();
            var audio = await ReadSampleAsync(filePath, cancellationToken);
            var features = await Task.Run(() => ClapFeatureExtractor.Extract(audio), CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            var values = await Task.Run(() => RunModel(features), CancellationToken.None);
            cancellationToken.ThrowIfCancellationRequested();
            TryWriteCache(filePath, values);
            return new ClapEmbeddingResult(values, false, ModelId);
        }
        finally { _gate.Release(); }
    }

    public static double CosineSimilarity(IReadOnlyList<float> left, IReadOnlyList<float> right)
    {
        if (left.Count == 0 || left.Count != right.Count) return 0;
        double dot = 0, leftNorm = 0, rightNorm = 0;
        for (var index = 0; index < left.Count; index++)
        {
            dot += left[index] * right[index];
            leftNorm += left[index] * left[index];
            rightNorm += right[index] * right[index];
        }
        return leftNorm <= 0 || rightNorm <= 0 ? 0 : dot / Math.Sqrt(leftNorm * rightNorm);
    }

    private void EnsureSession()
    {
        if (_session is not null) return;
        if (!File.Exists(_modelPath)) throw new FileNotFoundException("O modelo compacto CLAP não acompanha esta instalação.", _modelPath);
        using var options = new SessionOptions
        {
            ExecutionMode = ExecutionMode.ORT_SEQUENTIAL,
            InterOpNumThreads = 1,
            IntraOpNumThreads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4),
            GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL
        };
        _session = new InferenceSession(_modelPath, options);
    }

    private float[] RunModel(float[] features)
    {
        if (_session is null) throw new InvalidOperationException("Sessão CLAP não inicializada.");
        var tensor = new DenseTensor<float>(features, [1, 1, ClapFeatureExtractor.FrameCount, ClapFeatureExtractor.MelCount]);
        var input = NamedOnnxValue.CreateFromTensor("input_features", tensor);
        using var results = _session.Run([input]);
        var values = results.First(result => result.Name == "audio_embeds").AsEnumerable<float>().ToArray();
        if (values.Length != 512 || values.Any(value => !float.IsFinite(value))) throw new InvalidDataException("O CLAP retornou um embedding inválido.");
        double norm = Math.Sqrt(values.Sum(value => value * value));
        if (norm <= 0) throw new InvalidDataException("O CLAP retornou um embedding vazio.");
        for (var index = 0; index < values.Length; index++) values[index] = (float)(values[index] / norm);
        return values;
    }

    private static async Task<float[]> ReadSampleAsync(string filePath, CancellationToken cancellationToken)
    {
        using var stream = OpenAudio(filePath);
        if (stream.TotalTime > TimeSpan.FromSeconds(SampleSeconds))
            stream.CurrentTime = TimeSpan.FromSeconds(Math.Max(0, stream.TotalTime.TotalSeconds * .45 - SampleSeconds / 2d));
        ISampleProvider samples = stream is ISampleProvider direct ? direct : stream.ToSampleProvider();
        samples = new MonoMixSampleProvider(samples);
        if (samples.WaveFormat.SampleRate != SampleRate) samples = new WdlResamplingSampleProvider(samples, SampleRate);

        var output = new float[SampleRate * SampleSeconds];
        var offset = 0;
        while (offset < output.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = samples.Read(output, offset, Math.Min(8192, output.Length - offset));
            if (read <= 0) break;
            offset += read;
            if ((offset & 32767) == 0) await Task.Yield();
        }
        if (offset < SampleRate) throw new InvalidDataException("Áudio curto ou formato indisponível para o CLAP.");
        // O restante permanece em silêncio, que corresponde ao repeatpad usado pelo modelo.
        return output;
    }

    private static WaveStream OpenAudio(string filePath)
    {
        try { return new AudioFileReader(filePath); }
        catch (Exception first) when (first is InvalidOperationException or NotSupportedException or FormatException)
        {
            try { return new MediaFoundationReader(filePath); }
            catch (Exception second) when (second is InvalidOperationException or NotSupportedException or System.Runtime.InteropServices.COMException)
            {
                throw new InvalidDataException("Formato não pôde ser decodificado pelo Windows para análise CLAP.", second);
            }
        }
    }

    private float[]? TryReadCache(string filePath)
    {
        try
        {
            var info = new FileInfo(filePath);
            var cachePath = CachePath(filePath);
            if (!File.Exists(cachePath)) return null;
            using var reader = new BinaryReader(File.OpenRead(cachePath), Encoding.UTF8, false);
            if (reader.ReadString() != ModelId || reader.ReadInt64() != info.Length || reader.ReadInt64() != info.LastWriteTimeUtc.Ticks) return null;
            if (reader.ReadInt32() != 512) return null;
            var values = new float[512];
            for (var index = 0; index < values.Length; index++) values[index] = reader.ReadSingle();
            return values.All(float.IsFinite) ? values : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or EndOfStreamException) { return null; }
    }

    private void TryWriteCache(string filePath, float[] values)
    {
        try
        {
            Directory.CreateDirectory(_cacheFolder);
            var info = new FileInfo(filePath);
            var destination = CachePath(filePath);
            var temporary = destination + ".tmp";
            try
            {
                using (var writer = new BinaryWriter(File.Create(temporary), Encoding.UTF8, false))
                {
                    writer.Write(ModelId); writer.Write(info.Length); writer.Write(info.LastWriteTimeUtc.Ticks); writer.Write(values.Length);
                    foreach (var value in values) writer.Write(value);
                }
                File.Move(temporary, destination, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Debug.WriteLine($"Cache CLAP não gravado: {ex.Message}"); }
    }

    private string CachePath(string filePath) => Path.Combine(_cacheFolder,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(filePath).ToUpperInvariant()))) + ".clap");

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0) return;
        await _gate.WaitAsync();
        try { _session?.Dispose(); _session = null; }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
        GC.SuppressFinalize(this);
    }

    private sealed class MonoMixSampleProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private float[] _sourceBuffer = [];
        public MonoMixSampleProvider(ISampleProvider source)
        {
            _source = source;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);
        }
        public WaveFormat WaveFormat { get; }
        public int Read(float[] buffer, int offset, int count)
        {
            var channels = _source.WaveFormat.Channels;
            if (channels == 1) return _source.Read(buffer, offset, count);
            var needed = count * channels;
            if (_sourceBuffer.Length < needed) _sourceBuffer = new float[needed];
            var sourceRead = _source.Read(_sourceBuffer, 0, needed);
            var frames = sourceRead / channels;
            for (var frame = 0; frame < frames; frame++)
            {
                double sum = 0;
                for (var channel = 0; channel < channels; channel++) sum += _sourceBuffer[frame * channels + channel];
                buffer[offset + frame] = (float)(sum / channels);
            }
            return frames;
        }
    }
}

public sealed record ClapEmbeddingResult(float[] Embedding, bool FromCache, string Model);
