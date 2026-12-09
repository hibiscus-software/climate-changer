/*
 * Copyright (C), 2026 Hibiscus Software. Some rights reserved. This work is
 * licensed under the terms of the MIT license which can be found in the
 * root directory of this project.
 */

using System.Collections.Generic;
using ProtoBuf;

namespace ClimateChanger;

/// <summary>Climate adjustments for one map region.</summary>
[ProtoContract]
public class RegionClimate
{
    /// <summary>Degrees Celsius added to the natural temperature.</summary>
    [ProtoMember(1)]
    public float TemperatureOffset { get; set; }

    /// <summary>Multiplier applied to the natural rainfall (result is clamped to 0..1).</summary>
    [ProtoMember(2)]
    public float RainfallMultiplier { get; set; } = 1f;

    public bool IsDefault => TemperatureOffset == 0f && RainfallMultiplier == 1f;

    public RegionClimate Clone() => new() { TemperatureOffset = TemperatureOffset, RainfallMultiplier = RainfallMultiplier };
}

/// <summary>All region overrides. Used both as the network packet and the save-game payload.</summary>
[ProtoContract]
public class ClimateOverrides
{
    /// <summary>Keyed by <see cref="ClimateChangerModSystem.RegionKey"/>.</summary>
    [ProtoMember(1)]
    public Dictionary<long, RegionClimate> Regions { get; set; } = new();
}
