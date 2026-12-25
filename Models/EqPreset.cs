namespace NordicAirPlayer.Models;

public sealed class EqPreset
{
    public string Key { get; init; } = string.Empty;
    public float[] Gains { get; init; } = new float[10];

    public static readonly float[] Frequencies =
    [
        31f, 62f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f
    ];

    public static readonly string[] FrequencyLabels =
    [
        "31", "62", "125", "250", "500", "1K", "2K", "4K", "8K", "16K"
    ];

    public static IReadOnlyList<EqPreset> BuiltInPresets { get; } =
    [
        new EqPreset { Key = "Flat", Gains = [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f] },
        new EqPreset { Key = "Rock", Gains = [4.5f, 3.5f, 2.0f, -1.5f, -2.0f, 0.5f, 2.5f, 4.0f, 4.5f, 4.0f] },
        new EqPreset { Key = "Pop", Gains = [-1.5f, 1.5f, 3.5f, 4.0f, 2.0f, -0.5f, 1.5f, 2.5f, 3.0f, 2.0f] },
        new EqPreset { Key = "Jazz", Gains = [3.0f, 2.0f, 1.0f, 2.0f, -1.5f, -1.5f, 0.5f, 2.0f, 3.0f, 3.5f] },
        new EqPreset { Key = "Classical", Gains = [4.0f, 3.0f, 2.0f, 1.0f, -1.0f, -1.0f, 0.5f, 2.5f, 3.5f, 4.0f] },
        new EqPreset { Key = "Bass Boost", Gains = [7.5f, 6.0f, 4.5f, 2.5f, 0.5f, 0f, 0f, 0f, 0.5f, 0.5f] },
        new EqPreset { Key = "Electronic", Gains = [5.5f, 4.5f, 2.0f, -1.0f, -1.5f, 0.5f, 2.0f, 3.5f, 4.5f, 4.0f] },
        new EqPreset { Key = "Vocal", Gains = [-2.0f, -1.5f, 0f, 2.0f, 3.5f, 4.5f, 3.5f, 2.0f, 0.5f, -1.0f] },
        new EqPreset { Key = "Acoustic", Gains = [2.5f, 2.0f, 1.0f, 1.0f, 1.5f, 1.0f, 2.0f, 3.0f, 2.5f, 1.5f] },
        new EqPreset { Key = "Lo-Fi", Gains = [3.0f, 2.5f, 1.5f, 1.0f, 0f, -1.0f, -2.5f, -4.0f, -5.5f, -6.5f] },
        new EqPreset { Key = "Night Mode", Gains = [-3.0f, -2.0f, 0f, 1.5f, 2.5f, 2.5f, 1.5f, 0f, -1.5f, -2.5f] }
    ];

    public static IReadOnlyList<EqPreset> RoomProfiles { get; } =
    [
        new EqPreset { Key = "Flat Room", Gains = [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f] },
        new EqPreset { Key = "Small Room", Gains = [-2.5f, -3.5f, -3.0f, -1.5f, 0f, 0.5f, 1.0f, 1.5f, 1.0f, 0.5f] },
        new EqPreset { Key = "Warm Hall", Gains = [1.5f, 1.0f, 0.5f, 0f, -0.5f, 0f, 0.5f, 1.0f, -1.0f, -2.0f] },
        new EqPreset { Key = "Nearfield", Gains = [1.0f, 0.5f, -1.0f, -1.5f, 0f, 1.0f, 1.5f, 1.0f, 0.5f, 0f] }
    ];

    // Popular AutoEQ-inspired target correction curves (gentle +/- dB adjustments)
    public static IReadOnlyList<EqPreset> HeadphoneProfiles { get; } =
    [
        new EqPreset { Key = "None", Gains = [0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f] },
        new EqPreset { Key = "AirPods Pro 2", Gains = [1.0f, 0.5f, -0.5f, -1.0f, 0.5f, 1.0f, 0.5f, 1.0f, 1.5f, 1.0f] },
        new EqPreset { Key = "Sony WH-1000XM5", Gains = [-1.5f, -2.0f, -1.5f, -0.5f, 1.0f, 1.5f, 1.5f, 1.0f, 0.5f, 0.5f] },
        new EqPreset { Key = "Sony WH-1000XM4", Gains = [-2.5f, -3.0f, -2.5f, -1.0f, 1.0f, 1.5f, 2.0f, 1.5f, 1.0f, 0.5f] },
        new EqPreset { Key = "Sennheiser HD 600", Gains = [3.5f, 2.5f, 1.0f, 0f, -0.5f, 0f, 0.5f, 0.5f, 1.0f, 1.5f] },
        new EqPreset { Key = "Galaxy Buds2 Pro", Gains = [0.5f, 0f, -0.5f, -0.5f, 0f, 0.5f, 0f, -1.0f, -1.5f, 0.5f] },
        new EqPreset { Key = "Marshall Major IV", Gains = [-2.0f, -2.5f, -1.5f, 0.5f, 1.5f, 1.5f, 1.0f, 0.5f, 0f, 1.0f] }
    ];
}
