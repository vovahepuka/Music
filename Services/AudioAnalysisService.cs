using NordicAirPlayer.Services.Audio;
using SoundFlow.Backends.MiniAudio;
using SoundFlow.Providers;
using SoundFlow.Structs;

namespace NordicAirPlayer.Services;

public sealed class AudioAnalysisService : IDisposable
{
    private readonly Lazy<MiniAudioEngine> _analysisEngine = new(() => new MiniAudioEngine());
    private readonly Lock _analyzeLock = new();

    public sealed record TrackAnalysisResult(
        double IntegratedLufs,
        double TrimStartSeconds,
        double TrimEndSeconds,
        double DurationSeconds,
        float[] WaveformPeaks,
        double EstimatedBpm,
        double EnergyScore);

    public async Task<TrackAnalysisResult?> AnalyzeTrackAsync(
        string filePath,
        double silenceThresholdDb,
        CancellationToken ct = default)
    {
        if (!File.Exists(filePath))
            return null;

        return await Task.Run(() =>
        {
            lock (_analyzeLock)
            {
                return AnalyzeInternal(_analysisEngine.Value, filePath, silenceThresholdDb, ct);
            }
        }, ct);
    }

    private static TrackAnalysisResult? AnalyzeInternal(
        MiniAudioEngine engine,
        string filePath,
        double silenceThresholdDb,
        CancellationToken ct)
    {
        var format = AudioFormat.Cd; // 44.1 kHz, 2ch, float32
        using var fs = File.OpenRead(filePath);
        using var provider = new StreamDataProvider(engine, format, fs);

        const int sampleRate = 44100;
        const int channels = 2;
        int totalSamples = provider.Length;

        // Fast strided path for tracks > 30s that support seeking
        if (provider.CanSeek && totalSamples > sampleRate * channels * 30)
            return AnalyzeStridedFast(provider, sampleRate, channels, totalSamples, silenceThresholdDb, ct);

        return AnalyzeFullLinear(provider, sampleRate, channels, silenceThresholdDb, ct);
    }

    private static TrackAnalysisResult? AnalyzeStridedFast(
        StreamDataProvider provider,
        int sampleRate,
        int channels,
        int totalSamples,
        double silenceThresholdDb,
        CancellationToken ct)
    {
        double durationSeconds = totalSamples / (double)(sampleRate * channels);
        int blockFrames = sampleRate / 50; // 20 ms
        int blockSamples = blockFrames * channels;
        var chunk = new float[blockSamples];

        // 1. Scan first 12 seconds for leading silence boundary
        int edgeBlocksMax = 12 * 50; // 600 blocks = 12s
        double trimStart = 0;
        bool foundSoundStart = false;
        provider.Seek(0);

        for (int b = 0; b < edgeBlocksMax && !ct.IsCancellationRequested; b++)
        {
            int read = provider.ReadBytes(chunk);
            if (read <= 0) break;
            int frames = read / channels;
            double db = ComputeBlockDb(chunk, frames, channels);
            if (db >= silenceThresholdDb)
            {
                trimStart = b * 0.02;
                foundSoundStart = true;
                break;
            }
        }
        if (!foundSoundStart) trimStart = 0;

        // 2. Scan last 12 seconds for trailing silence boundary
        int tailSamples = Math.Min(totalSamples, 12 * sampleRate * channels);
        int tailStartSample = Math.Max(0, totalSamples - tailSamples);
        // Align to stereo frame
        tailStartSample -= tailStartSample % channels;
        provider.Seek(tailStartSample);

        var tailDbs = new List<double>();
        while (!ct.IsCancellationRequested)
        {
            int read = provider.ReadBytes(chunk);
            if (read <= 0) break;
            int frames = read / channels;
            if (frames <= 0) break;
            tailDbs.Add(ComputeBlockDb(chunk, frames, channels));
        }

        int lastSoundIdx = tailDbs.Count - 1;
        while (lastSoundIdx > 0 && tailDbs[lastSoundIdx] < silenceThresholdDb)
            lastSoundIdx--;

        double tailOffsetSec = tailStartSample / (double)(sampleRate * channels);
        double trimEnd = Math.Min(durationSeconds, tailOffsetSec + (lastSoundIdx + 1) * 0.02);

        if (trimEnd - trimStart < Math.Min(2.0, durationSeconds * 0.5))
        {
            trimStart = 0;
            trimEnd = durationSeconds;
        }

        // 3. Sample 20 x 300ms chunks evenly across the track for BS.1770 LUFS + 64-bucket waveform
        const int sampleChunks = 20;
        int strideFrames = sampleRate * 3 / 10; // 300 ms
        var strideBuf = new float[strideFrames * channels];

        var preFilter = new StereoBiquad();
        preFilter.SetBs1770PreFilter(sampleRate);
        var rlbFilter = new StereoBiquad();
        rlbFilter.SetBs1770RlbHighPass(sampleRate);

        var energies = new List<double>(sampleChunks);
        var chunkPeaks = new float[sampleChunks];

        for (int c = 0; c < sampleChunks && !ct.IsCancellationRequested; c++)
        {
            double frac = (c + 0.5) / sampleChunks;
            int pos = Math.Clamp((int)(frac * (totalSamples - strideBuf.Length)), 0, Math.Max(0, totalSamples - channels));
            pos -= pos % channels;
            provider.Seek(pos);

            int read = provider.ReadBytes(strideBuf);
            int frames = read / channels;
            if (frames <= 0) continue;

            preFilter.Reset();
            rlbFilter.Reset();

            double kSq = 0;
            float maxP = 0f;
            for (int f = 0; f < frames; f++)
            {
                float l = strideBuf[f * channels];
                float r = strideBuf[f * channels + 1];
                float absMax = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                if (absMax > maxP) maxP = absMax;

                preFilter.ProcessStereo(ref l, ref r);
                rlbFilter.ProcessStereo(ref l, ref r);
                kSq += 0.5 * (l * l + r * r);
            }

            energies.Add(kSq / frames);
            chunkPeaks[c] = maxP;
        }

        double lufs = energies.Count > 0 ? ComputeGatedLufsDirect(energies) : -14.0;

        const int bucketCount = 64;
        var peaks = new float[bucketCount];
        for (int b = 0; b < bucketCount; b++)
        {
            double t = b / (double)(bucketCount - 1) * (sampleChunks - 1);
            int i0 = Math.Clamp((int)Math.Floor(t), 0, sampleChunks - 1);
            int i1 = Math.Clamp(i0 + 1, 0, sampleChunks - 1);
            float frac = (float)(t - i0);
            float interp = chunkPeaks[i0] * (1f - frac) + chunkPeaks[i1] * frac;
            peaks[b] = Math.Clamp(interp, 0.05f, 1.0f);
        }

        // Reflect trimmed edges on first & last 2 buckets
        if (trimStart > 0.25) { peaks[0] = 0.05f; peaks[1] = 0.06f; }
        if (durationSeconds - trimEnd > 0.25) { peaks[^1] = 0.05f; peaks[^2] = 0.06f; }

        double fallbackEnergy = Math.Clamp((lufs + 24.0) / 16.0, 0.0, 1.0);
        NormalizePeaks(peaks);
        return new TrackAnalysisResult(lufs, trimStart, trimEnd, durationSeconds, peaks, 110.0, fallbackEnergy);
    }

    private static (double bpm, double energy) EstimateTempoAndEnergy(List<float> blockPeaks20Ms, double lufs)
    {
        double lufsNorm = Math.Clamp((lufs + 24.0) / 16.0, 0.0, 1.0);
        if (blockPeaks20Ms.Count < 100)
            return (110.0, lufsNorm);

        // Positive onset flux at 50 Hz (20ms blocks)
        int n = Math.Min(blockPeaks20Ms.Count, 4500); // up to 90s for speed
        var onset = new double[n];
        double fluxSum = 0;
        for (int i = 1; i < n; i++)
        {
            double d = Math.Max(0.0, blockPeaks20Ms[i] - blockPeaks20Ms[i - 1]);
            onset[i] = d;
            fluxSum += d;
        }

        // Autocorrelation over 65..175 BPM => lag 17..46 frames (at 50 fps)
        int bestLag = 25; // ~120 BPM
        double bestScore = -1;
        for (int lag = 17; lag <= 46; lag++)
        {
            double sum = 0;
            for (int i = lag; i < n; i++)
                sum += onset[i] * onset[i - lag];
            if (sum > bestScore)
            {
                bestScore = sum;
                bestLag = lag;
            }
        }

        double bpm = Math.Round(3000.0 / bestLag);
        double fluxDensity = Math.Clamp((fluxSum / n) * 14.0, 0.0, 1.0);
        double energy = Math.Clamp(lufsNorm * 0.65 + fluxDensity * 0.35, 0.0, 1.0);
        return (bpm, energy);
    }

    private static TrackAnalysisResult? AnalyzeFullLinear(
        StreamDataProvider provider,
        int sampleRate,
        int channels,
        double silenceThresholdDb,
        CancellationToken ct)
    {
        int blockFrames = sampleRate / 50; // 20 ms
        var chunk = new float[blockFrames * channels];

        var preFilter = new StereoBiquad();
        preFilter.SetBs1770PreFilter(sampleRate);
        var rlbFilter = new StereoBiquad();
        rlbFilter.SetBs1770RlbHighPass(sampleRate);

        var blockRmsDb = new List<double>();
        var kWeightedBlockEnergies = new List<double>();
        var rawBlockPeaks = new List<float>();
        long totalFrames = 0;

        while (!ct.IsCancellationRequested)
        {
            int readSamples = provider.ReadBytes(chunk);
            if (readSamples <= 0) break;

            int frames = readSamples / channels;
            if (frames <= 0) break;

            totalFrames += frames;
            double sumRawSq = 0;
            double sumKWeightSq = 0;
            float maxPeak = 0f;

            for (int f = 0; f < frames; f++)
            {
                float l = chunk[f * channels];
                float r = chunk[f * channels + 1];

                float absMax = MathF.Max(MathF.Abs(l), MathF.Abs(r));
                if (absMax > maxPeak) maxPeak = absMax;

                sumRawSq += 0.5 * (l * l + r * r);

                float kl = l;
                float kr = r;
                preFilter.ProcessStereo(ref kl, ref kr);
                rlbFilter.ProcessStereo(ref kl, ref kr);
                sumKWeightSq += 0.5 * (kl * kl + kr * kr);
            }

            double rms = Math.Sqrt(sumRawSq / frames + 1e-12);
            blockRmsDb.Add(20.0 * Math.Log10(rms + 1e-9));
            kWeightedBlockEnergies.Add(sumKWeightSq / frames);
            rawBlockPeaks.Add(maxPeak);
        }

        if (totalFrames == 0 || blockRmsDb.Count == 0)
            return null;

        double durationSeconds = totalFrames / (double)sampleRate;
        double lufs = ComputeGatedLufs(kWeightedBlockEnergies);

        const double blockSec = 0.02;
        int startBlock = 0;
        while (startBlock < blockRmsDb.Count && blockRmsDb[startBlock] < silenceThresholdDb)
            startBlock++;

        int endBlock = blockRmsDb.Count - 1;
        while (endBlock > startBlock && blockRmsDb[endBlock] < silenceThresholdDb)
            endBlock--;

        double trimStart = startBlock * blockSec;
        double trimEnd = Math.Min(durationSeconds, (endBlock + 1) * blockSec);

        if (trimEnd - trimStart < Math.Min(2.0, durationSeconds * 0.5))
        {
            trimStart = 0;
            trimEnd = durationSeconds;
        }

        const int bucketCount = 64;
        var peaks = new float[bucketCount];
        for (int b = 0; b < bucketCount; b++)
        {
            int i0 = b * rawBlockPeaks.Count / bucketCount;
            int i1 = Math.Max(i0 + 1, (b + 1) * rawBlockPeaks.Count / bucketCount);
            float p = 0;
            for (int i = i0; i < i1 && i < rawBlockPeaks.Count; i++)
                if (rawBlockPeaks[i] > p) p = rawBlockPeaks[i];
            peaks[b] = Math.Clamp(p, 0.04f, 1.0f);
        }

        double fallbackEnergy = Math.Clamp((lufs + 24.0) / 16.0, 0.0, 1.0);
        NormalizePeaks(peaks);
        return new TrackAnalysisResult(lufs, trimStart, trimEnd, durationSeconds, peaks, 110.0, fallbackEnergy);
    }

    private static double ComputeBlockDb(float[] chunk, int frames, int channels)
    {
        double sumSq = 0;
        for (int f = 0; f < frames; f++)
        {
            float l = chunk[f * channels];
            float r = channels > 1 ? chunk[f * channels + 1] : l;
            sumSq += 0.5 * (l * l + r * r);
        }
        double rms = Math.Sqrt(sumSq / Math.Max(1, frames) + 1e-12);
        return 20.0 * Math.Log10(rms + 1e-9);
    }

    private static void NormalizePeaks(float[] peaks)
    {
        float maxWave = peaks.Max();
        if (maxWave > 0.05f && maxWave < 0.85f)
        {
            float boost = 0.85f / maxWave;
            for (int i = 0; i < peaks.Length; i++)
                peaks[i] = Math.Clamp(peaks[i] * boost, 0.04f, 1.0f);
        }
    }

    private static double ComputeGatedLufsDirect(List<double> gatingValues)
    {
        double absThreshold = Math.Pow(10.0, (-70.0 + 0.691) / 10.0);
        var absGated = gatingValues.Where(e => e > absThreshold).ToList();
        if (absGated.Count == 0)
            return -36.0;

        double ungatedMean = absGated.Average();
        double ungatedLufs = -0.691 + 10.0 * Math.Log10(ungatedMean + 1e-12);
        double relThreshold = Math.Pow(10.0, (ungatedLufs - 10.0 + 0.691) / 10.0);
        var relGated = absGated.Where(e => e > relThreshold).ToList();
        double finalMean = relGated.Count > 0 ? relGated.Average() : ungatedMean;
        return Math.Clamp(-0.691 + 10.0 * Math.Log10(finalMean + 1e-12), -36.0, -5.0);
    }

    private static double ComputeGatedLufs(List<double> blockEnergies20Ms)
    {
        const int windowBlocks = 20;
        const int hopBlocks = 5;

        var gatingValues = new List<double>();
        if (blockEnergies20Ms.Count < windowBlocks)
        {
            gatingValues.Add(blockEnergies20Ms.Average());
        }
        else
        {
            for (int i = 0; i <= blockEnergies20Ms.Count - windowBlocks; i += hopBlocks)
            {
                double sum = 0;
                for (int k = 0; k < windowBlocks; k++)
                    sum += blockEnergies20Ms[i + k];
                gatingValues.Add(sum / windowBlocks);
            }
        }
        return ComputeGatedLufsDirect(gatingValues);
    }

    public void Dispose()
    {
        if (_analysisEngine.IsValueCreated)
        {
            try { _analysisEngine.Value.Dispose(); } catch { }
        }
    }
}
