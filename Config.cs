using System.Collections.Generic;
using System.ComponentModel;
using UnityEngine;

namespace Qlz;

/// <summary>The settings the plugin runs with: the build's defaults plus the server's operational overrides.</summary>
public sealed class Config
{
    // At the top of the road from the Surface spawn, its back to the garage pavement kerb and facing down the road at
    // arriving squads, beside the Minecraft chest and north of every vehicle lane.
    internal static readonly Vector3 SpawnRoadPosition = new(-20.75f, 297.3f, -29.84f);
    internal static readonly Vector3 SpawnRoadRotation = new(0f, 0f, 0f);

    public bool IsEnabled { get; set; } = true;
    public Vector3 MachinePosition { get; set; } = SpawnRoadPosition;
    public Vector3 MachineRotation { get; set; } = SpawnRoadRotation;
    public float MachineScale { get; set; } = 10f;
    public float MachineMusicRadius { get; set; } = 10f;
    public float MachineMusicVolume { get; set; } = 1f;
    public float PersonalCooldown { get; set; } = 2f;
    public Dictionary<string, string> BlockedReinforcementForces { get; set; } = new()
    {
        ["tau9"] = "<color=#2AA6FF><b>认知/现实屏蔽生效</b></color>\n<color=#EAF6FF>你的模因植入与现实锚定装置屏蔽了 SCP-294 的异常效应，饮料机对你毫无反应 嘻嘻~</color>",
    };
    public bool SpawnOnRoundStart { get; set; } = true;
    public float SpawnDelay { get; set; } = 60f;
    public ushort SpawnBroadcastDuration { get; set; } = 4;
    public string JiahaoMusicPath { get; set; } = "jh.ogg";
    public float JiahaoMusicRadius { get; set; } = 10f;
    public float JiahaoMusicVolume { get; set; } = 1f;
    public float HintMessageDuration { get; set; } = 6f;
    public float ItemHintY { get; set; } = 790f;
}

/// <summary>
/// The complete config.yml contract. A missing or blank value keeps the installed build's default;
/// drink odds, durations and effect strengths are in <see cref="Tuning"/> and are not read from the file.
/// </summary>
public sealed class OperationalConfig
{
    [Description("Missing or blank values inherit the installed build. Set false or 0 explicitly to override a default.")]
    public bool? IsEnabled { get; set; }

    [Description("Cabinet position, projected onto the floor below when spawned. Build default: x -20.75, y 297.3, z -29.84 (the Surface spawn road).")]
    public VectorOverride MachinePosition { get; set; } = new();

    [Description("Cabinet rotation; the front faces local negative Z. Build default: all 0.")]
    public VectorOverride MachineRotation { get; set; } = new();

    [Description("Model size: 10 (default) gives the authored 2.2-metre cabinet; other values scale proportionally.")]
    public float? MachineScale { get; set; }

    [Description("Cabinet music hearing radius in metres, clamped to 1-100. Default 10.")]
    public float? MachineMusicRadius { get; set; }

    [Description("Cabinet music volume, clamped to 0-2; 0 disables the stream. Default 1.")]
    public float? MachineMusicVolume { get; set; }

    [Description("Seconds before the same player can use the machine again. Default 2.")]
    public float? PersonalCooldown { get; set; }

    [Description("Reinforcement force ids barred from the machine, each mapped to its refusal hint. A listed map replaces the default, which bars tau9; {} bars nobody.")]
    public Dictionary<string, string>? BlockedReinforcementForces { get; set; }

    [Description("Spawn the cabinet automatically each round. Default true.")]
    public bool? SpawnOnRoundStart { get; set; }

    [Description("Seconds after round start before the cabinet spawns. Default 60.")]
    public float? SpawnDelay { get; set; }

    [Description("Seconds the spawn announcement shows; 0 turns it off. Default 4.")]
    public ushort? SpawnBroadcastDuration { get; set; }

    [Description("Jiahao music: jh.ogg beside the DLL, else the embedded track, or an absolute OGG Vorbis path.")]
    public string? JiahaoMusicPath { get; set; }

    [Description("Jiahao music hearing radius in metres. Default 10.")]
    public float? JiahaoMusicRadius { get; set; }

    [Description("Jiahao music volume. Default 1.")]
    public float? JiahaoMusicVolume { get; set; }

    [Description("Seconds claim, use and ending notices show. Default 6.")]
    public float? HintMessageDuration { get; set; }

    [Description("Vertical position of the held-bottle card. Default 790.")]
    public float? ItemHintY { get; set; }

    // LabAPI reads an empty or comment-only YAML document as null.
    public static Config ResolveOrDefault(OperationalConfig? overrides) => (overrides ?? new OperationalConfig()).Resolve();

    public Config Resolve()
    {
        Config config = new();
        config.IsEnabled = IsEnabled ?? config.IsEnabled;
        config.MachinePosition = MachinePosition?.Apply(config.MachinePosition) ?? config.MachinePosition;
        config.MachineRotation = MachineRotation?.Apply(config.MachineRotation) ?? config.MachineRotation;
        config.MachineScale = MachineScale ?? config.MachineScale;
        config.MachineMusicRadius = MachineMusicRadius ?? config.MachineMusicRadius;
        config.MachineMusicVolume = MachineMusicVolume ?? config.MachineMusicVolume;
        config.PersonalCooldown = PersonalCooldown ?? config.PersonalCooldown;
        config.BlockedReinforcementForces = BlockedReinforcementForces ?? config.BlockedReinforcementForces;
        config.SpawnOnRoundStart = SpawnOnRoundStart ?? config.SpawnOnRoundStart;
        config.SpawnDelay = SpawnDelay ?? config.SpawnDelay;
        config.SpawnBroadcastDuration = SpawnBroadcastDuration ?? config.SpawnBroadcastDuration;
        config.JiahaoMusicPath = string.IsNullOrWhiteSpace(JiahaoMusicPath) ? config.JiahaoMusicPath : JiahaoMusicPath!;
        config.JiahaoMusicRadius = JiahaoMusicRadius ?? config.JiahaoMusicRadius;
        config.JiahaoMusicVolume = JiahaoMusicVolume ?? config.JiahaoMusicVolume;
        config.HintMessageDuration = HintMessageDuration ?? config.HintMessageDuration;
        config.ItemHintY = ItemHintY ?? config.ItemHintY;
        return config;
    }
}

/// <summary>A vector whose blank components keep the build's value.</summary>
public sealed class VectorOverride
{
    public float? X { get; set; }
    public float? Y { get; set; }
    public float? Z { get; set; }

    internal Vector3 Apply(Vector3 baseline) => new(X ?? baseline.x, Y ?? baseline.y, Z ?? baseline.z);
}
