using NordicAirPlayer.Models;

namespace NordicAirPlayer.Services;

public static class DemoLibrarySeeder
{
    public static void SeedIfEmpty(List<TrackItem> library, List<PlaylistModel> playlists)
    {
        if (library.Count > 0)
            return;

        AppPaths.EnsureCreated();

        var specs = new[]
        {
            new DemoSpec("01_Fjord_Light.wav", "Fjord Light", "Sven Lind", "Fjord Light", 1, 18.0, 0.42f, 1.25, 1.35, 0, [220f, 277.18f, 329.63f, 440f]),
            new DemoSpec("02_Morning_Mist.wav", "Morning Mist", "Sven Lind", "Fjord Light", 2, 16.0, 0.35f, 1.05, 1.20, 0, [196f, 246.94f, 293.66f, 392f]),
            new DemoSpec("03_Sub_Zero_Echoes.wav", "Sub-Zero Echoes", "K. Larsen", "Fjord Light", 3, 17.5, 0.38f, 1.10, 1.25, 0, [185f, 233.08f, 277.18f, 369.99f]),
            new DemoSpec("04_Pine_And_Fog.wav", "Pine & Fog", "Freja Berg", "Pine & Fog", 1, 19.0, 0.37f, 1.15, 1.30, 1, [174.61f, 220f, 261.63f, 349.23f]),
            new DemoSpec("05_Glass_Etudes.wav", "Glass Etudes", "Emil Nyström", "Glass Etudes", 1, 17.0, 0.78f, 1.30, 1.25, 2, [261.63f, 329.63f, 392f, 523.25f]),
            new DemoSpec("06_Boreal_Drift.wav", "Boreal Drift", "Oslo Sound Lab", "Boreal Drift", 1, 20.0, 0.44f, 1.10, 1.40, 3, [146.83f, 220f, 293.66f, 369.99f]),
            new DemoSpec("07_Winter_Mono.wav", "Winter Mono", "Astrid Holm", "Winter Mono", 1, 16.5, 0.34f, 1.05, 1.15, 4, [207.65f, 261.63f, 311.13f, 415.30f]),
            new DemoSpec("08_Birch_And_Air.wav", "Birch & Air", "Henrik Solberg", "Birch & Air", 1, 18.5, 0.40f, 1.20, 1.30, 5, [246.94f, 293.66f, 369.99f, 493.88f]),
            new DemoSpec("09_Solstice_IV.wav", "Solstice IV", "Kira Vester", "Solstice IV", 1, 17.5, 0.79f, 1.15, 1.20, 6, [293.66f, 369.99f, 440f, 587.33f]),
            new DemoSpec("10_Harbor_Dawn.wav", "Harbor Dawn", "M. Lindqvist", "Harbor Dawn", 1, 19.5, 0.39f, 1.25, 1.35, 7, [196f, 246.94f, 329.63f, 392f])
        };

        var seededPaths = new List<string>();
        DateTime baseTime = DateTime.UtcNow;

        for (int i = 0; i < specs.Length; i++)
        {
            var spec = specs[i];
            string wavPath = Path.Combine(AppPaths.SampleMusicDir, spec.FileName);
            if (!File.Exists(wavPath))
            {
                WriteSynthesizedWav(wavPath, spec);
                ApplyTags(wavPath, spec);
            }

            string coverPath = Path.Combine(AppPaths.CoversDir, $"demo_cover_{spec.CoverStyle}.png");
            if (!File.Exists(coverPath))
                MetadataAndCoverService.GenerateNordicCover(coverPath, spec.Album, spec.Artist, spec.CoverStyle);

            library.Add(new TrackItem
            {
                FilePath = wavPath,
                Title = spec.Title,
                Artist = spec.Artist,
                Album = spec.Album,
                TrackNumber = spec.TrackNumber,
                DurationSeconds = spec.DurationSeconds,
                TrimStartSeconds = spec.LeadSilenceSeconds,
                TrimEndSeconds = spec.DurationSeconds - spec.TrailSilenceSeconds,
                CoverPath = coverPath,
                DateAdded = baseTime.AddMinutes(-i),
                IsFavorite = i == 0 || i == 4
            });

            seededPaths.Add(wavPath);
        }

        if (playlists.Count == 0)
        {
            playlists.Add(new PlaylistModel
            {
                Name = "Nordic Chill",
                TrackPaths = seededPaths,
                CreatedAt = DateTime.UtcNow
            });
        }
    }

    private static void WriteSynthesizedWav(string path, DemoSpec spec)
    {
        const int sampleRate = 44100;
        const short channels = 2;
        const short bitsPerSample = 16;
        int totalFrames = (int)(spec.DurationSeconds * sampleRate);
        int leadFrames = (int)(spec.LeadSilenceSeconds * sampleRate);
        int trailFrames = (int)(spec.TrailSilenceSeconds * sampleRate);
        int activeEndFrame = totalFrames - trailFrames;

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write);
        using var bw = new BinaryWriter(fs);

        int byteRate = sampleRate * channels * (bitsPerSample / 8);
        short blockAlign = (short)(channels * (bitsPerSample / 8));
        int dataSize = totalFrames * blockAlign;

        // RIFF WAVE header
        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(byteRate);
        bw.Write(blockAlign);
        bw.Write(bitsPerSample);
        bw.Write("data"u8);
        bw.Write(dataSize);

        for (int i = 0; i < totalFrames; i++)
        {
            if (i < leadFrames || i >= activeEndFrame)
            {
                bw.Write((short)0);
                bw.Write((short)0);
                continue;
            }

            double t = (i - leadFrames) / (double)sampleRate;
            double activeDuration = (activeEndFrame - leadFrames) / (double)sampleRate;
            double env = 1.0;
            if (t < 0.8) env = t / 0.8;
            else if (t > activeDuration - 1.2) env = Math.Max(0, (activeDuration - t) / 1.2);

            double pulse = 0.72 + 0.28 * Math.Sin(2 * Math.PI * (0.45 + 0.1 * spec.CoverStyle) * t);
            double left = 0;
            double right = 0;

            for (int n = 0; n < spec.Chord.Length; n++)
            {
                double freq = spec.Chord[n];
                double mod = Math.Sin(2 * Math.PI * (n % 2 == 0 ? 0.25 : 0.33) * t);
                double toneL = Math.Sin(2 * Math.PI * freq * t + 0.15 * mod);
                double toneR = Math.Sin(2 * Math.PI * (freq * 1.002) * t - 0.15 * mod);
                double weight = 1.0 / (n + 1.1);
                left += toneL * weight;
                right += toneR * weight;
            }

            // Gentle harmonic sparkle
            double bell = Math.Sin(2 * Math.PI * spec.Chord[2] * 2.0 * t) * Math.Exp(-((t % 2.5) * 1.8)) * 0.22;
            double sampleL = Math.Clamp((left * 0.78 + bell) * spec.Amplitude * env * pulse, -0.96, 0.96);
            double sampleR = Math.Clamp((right * 0.78 + bell * 0.85) * spec.Amplitude * env * pulse, -0.96, 0.96);

            bw.Write((short)(sampleL * short.MaxValue));
            bw.Write((short)(sampleR * short.MaxValue));
        }
    }

    private static void ApplyTags(string path, DemoSpec spec)
    {
        try
        {
            using var file = TagLib.File.Create(path);
            file.Tag.Title = spec.Title;
            file.Tag.Performers = [spec.Artist];
            file.Tag.Album = spec.Album;
            file.Tag.Track = (uint)spec.TrackNumber;
            file.Save();
        }
        catch
        {
            // Ignore tag write errors on minimal WAV containers if any.
        }
    }

    private sealed record DemoSpec(
        string FileName,
        string Title,
        string Artist,
        string Album,
        int TrackNumber,
        double DurationSeconds,
        float Amplitude,
        double LeadSilenceSeconds,
        double TrailSilenceSeconds,
        int CoverStyle,
        float[] Chord);
}
