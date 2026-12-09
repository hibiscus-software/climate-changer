/*
 * Copyright (C), 2026 Hibiscus Software. Some rights reserved. This work is
 * licensed under the terms of the MIT license which can be found in the
 * root directory of this project.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace ClimateChanger;

public class ClimateChangerModSystem : ModSystem
{
    private const string ChannelName = "climatechanger";
    private const string SaveKey = "climatechanger:overrides";

    public const float MaxTemperatureOffset = 50f;
    public const float MaxRainfallMultiplier = 10f;

    private ICoreAPI api;
    private ICoreServerAPI sapi;
    private IServerNetworkChannel serverChannel;

    // Read from many threads by the climate hook; always replaced wholesale, never mutated in place.
    private volatile Dictionary<long, RegionClimate> overrides = new();

    public static long RegionKey(int regionX, int regionZ) => ((long)regionX << 32) | (uint)regionZ;

    public static (int X, int Z) RegionFromKey(long key) => ((int)(key >> 32), (int)key);

    public override void Start(ICoreAPI api)
    {
        this.api = api;
        api.Network.RegisterChannel(ChannelName).RegisterMessageType<ClimateOverrides>();
        api.Event.OnGetClimate += OnGetClimate;
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        sapi = api;
        serverChannel = api.Network.GetChannel(ChannelName);

        api.Event.SaveGameLoaded += LoadOverrides;
        api.Event.PlayerJoin += player => serverChannel.SendPacket(Snapshot(), player);

        RegisterCommands(api);
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        api.Network.GetChannel(ChannelName)
            .SetMessageHandler<ClimateOverrides>(packet => overrides = packet.Regions ?? new());
    }

    public override void Dispose()
    {
        if (api != null) api.Event.OnGetClimate -= OnGetClimate;
    }

    // ---- Climate hook -------------------------------------------------------------------------

    private void OnGetClimate(ref ClimateCondition climate, BlockPos pos, EnumGetClimateMode mode, double totalDays)
    {
        // Leave world generation alone so overrides never get baked into terrain and stay fully reversible.
        if (mode == EnumGetClimateMode.WorldGenValues || pos == null || climate == null) return;

        var current = overrides;
        if (current.Count == 0) return;

        int regionSize = api.World.BlockAccessor.RegionSize;
        if (!current.TryGetValue(RegionKey(pos.X / regionSize, pos.Z / regionSize), out var region)) return;

        climate.Temperature += region.TemperatureOffset;
        climate.Rainfall = GameMath.Clamp(climate.Rainfall * region.RainfallMultiplier, 0f, 1f);
    }

    // ---- Server state -------------------------------------------------------------------------

    private void LoadOverrides()
    {
        try
        {
            overrides = sapi.WorldManager.SaveGame.GetData<ClimateOverrides>(SaveKey)?.Regions ?? new();
        }
        catch (Exception e)
        {
            Mod.Logger.Error("Could not read saved climate overrides, starting empty: {0}", e);
            overrides = new();
        }
    }

    private ClimateOverrides Snapshot() => new() { Regions = overrides };

    private RegionClimate GetRegion(int regionX, int regionZ)
        => overrides.TryGetValue(RegionKey(regionX, regionZ), out var r) ? r : new RegionClimate();

    private void SetRegion(int regionX, int regionZ, RegionClimate value)
    {
        var updated = new Dictionary<long, RegionClimate>(overrides);
        long key = RegionKey(regionX, regionZ);
        if (value.IsDefault) updated.Remove(key);
        else updated[key] = value;

        overrides = updated;
        var snapshot = Snapshot();
        sapi.WorldManager.SaveGame.StoreData(SaveKey, snapshot);
        serverChannel.BroadcastPacket(snapshot);
    }

    // ---- Commands -----------------------------------------------------------------------------

    private void RegisterCommands(ICoreServerAPI api)
    {
        var parsers = api.ChatCommands.Parsers;

        api.ChatCommands.Create("climatechanger")
            .WithDescription(Lang.Get("climatechanger:cmd-desc"))
            .RequiresPrivilege(Privilege.chat)
            .BeginSubCommand("show")
                .WithDescription(Lang.Get("climatechanger:cmd-show-desc"))
                .WithArgs(parsers.OptionalInt("regionX"), parsers.OptionalInt("regionZ"))
                .HandleWith(args => WithRegion(args, 0, OnShow))
            .EndSubCommand()
            .BeginSubCommand("list")
                .WithDescription(Lang.Get("climatechanger:cmd-list-desc"))
                .HandleWith(_ => OnList())
            .EndSubCommand()
            .BeginSubCommand("set")
                .WithDescription(Lang.Get("climatechanger:cmd-set-desc"))
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("temp")
                    .WithDescription(Lang.Get("climatechanger:cmd-settemp-desc"))
                    .WithArgs(parsers.Float("offset"), parsers.OptionalInt("regionX"), parsers.OptionalInt("regionZ"))
                    .HandleWith(args => WithRegion(args, 1, (rx, rz) => OnSetTemperature(rx, rz, (float)args[0])))
                .EndSubCommand()
                .BeginSubCommand("rain")
                    .WithDescription(Lang.Get("climatechanger:cmd-setrain-desc"))
                    .WithArgs(parsers.Float("multiplier"), parsers.OptionalInt("regionX"), parsers.OptionalInt("regionZ"))
                    .HandleWith(args => WithRegion(args, 1, (rx, rz) => OnSetRainfall(rx, rz, (float)args[0])))
                .EndSubCommand()
            .EndSubCommand()
            .BeginSubCommand("reset")
                .WithDescription(Lang.Get("climatechanger:cmd-reset-desc"))
                .RequiresPrivilege(Privilege.controlserver)
                .WithArgs(parsers.OptionalInt("regionX"), parsers.OptionalInt("regionZ"))
                .HandleWith(args => WithRegion(args, 0, OnReset))
            .EndSubCommand();
    }

    /// <summary>
    /// Resolves the target region from the optional regionX/regionZ args at <paramref name="firstIndex"/>,
    /// falling back to the region the calling player is standing in.
    /// </summary>
    private TextCommandResult WithRegion(TextCommandCallingArgs args, int firstIndex, System.Func<int, int, TextCommandResult> handler)
    {
        bool hasX = !args.Parsers[firstIndex].IsMissing;
        bool hasZ = !args.Parsers[firstIndex + 1].IsMissing;

        if (hasX != hasZ) return TextCommandResult.Error(Lang.Get("climatechanger:err-both-coords"));
        if (hasX) return handler((int)args[firstIndex], (int)args[firstIndex + 1]);

        var entity = args.Caller.Entity;
        if (entity == null) return TextCommandResult.Error(Lang.Get("climatechanger:err-need-coords"));

        int regionSize = sapi.WorldManager.RegionSize;
        BlockPos pos = entity.Pos.AsBlockPos;
        return handler(pos.X / regionSize, pos.Z / regionSize);
    }

    private TextCommandResult OnShow(int rx, int rz)
    {
        var region = GetRegion(rx, rz);
        int size = sapi.WorldManager.RegionSize;
        var sb = new StringBuilder();
        sb.AppendLine(Lang.Get("climatechanger:show-header", rx, rz, rx * size, rz * size, (rx + 1) * size - 1, (rz + 1) * size - 1));
        sb.Append(region.IsDefault
            ? Lang.Get("climatechanger:show-none")
            : Lang.Get("climatechanger:show-values", FormatOffset(region.TemperatureOffset), region.RainfallMultiplier));
        return TextCommandResult.Success(sb.ToString());
    }

    private TextCommandResult OnList()
    {
        var current = overrides;
        if (current.Count == 0) return TextCommandResult.Success(Lang.Get("climatechanger:list-empty"));

        var sb = new StringBuilder(Lang.Get("climatechanger:list-header", current.Count));
        foreach (var (key, region) in current.OrderBy(kv => kv.Key))
        {
            var (rx, rz) = RegionFromKey(key);
            sb.AppendLine().Append(Lang.Get("climatechanger:list-entry", rx, rz, FormatOffset(region.TemperatureOffset), region.RainfallMultiplier));
        }
        return TextCommandResult.Success(sb.ToString());
    }

    private TextCommandResult OnSetTemperature(int rx, int rz, float offset)
    {
        if (float.IsNaN(offset) || Math.Abs(offset) > MaxTemperatureOffset)
            return TextCommandResult.Error(Lang.Get("climatechanger:err-temp-range", MaxTemperatureOffset));

        var region = GetRegion(rx, rz).Clone();
        region.TemperatureOffset = offset;
        SetRegion(rx, rz, region);
        return OnShow(rx, rz);
    }

    private TextCommandResult OnSetRainfall(int rx, int rz, float multiplier)
    {
        if (float.IsNaN(multiplier) || multiplier < 0f || multiplier > MaxRainfallMultiplier)
            return TextCommandResult.Error(Lang.Get("climatechanger:err-rain-range", MaxRainfallMultiplier));

        var region = GetRegion(rx, rz).Clone();
        region.RainfallMultiplier = multiplier;
        SetRegion(rx, rz, region);
        return OnShow(rx, rz);
    }

    private TextCommandResult OnReset(int rx, int rz)
    {
        SetRegion(rx, rz, new RegionClimate());
        return TextCommandResult.Success(Lang.Get("climatechanger:reset-done", rx, rz));
    }

    private static string FormatOffset(float offset) => (offset >= 0 ? "+" : "") + offset.ToString("0.#");
}
