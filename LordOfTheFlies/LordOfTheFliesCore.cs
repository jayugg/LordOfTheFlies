using System;
using System.Collections.Generic;
using System.Linq;
using JetBrains.Annotations;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace LordOfTheFlies;

// This is an experiment to try and work with a single file ;3

[UsedImplicitly(ImplicitUseKindFlags.InstantiatedNoFixedConstructorSignature)]
public class LordOfTheFliesCore : ModSystem
{
    #region Mod System
    private ILogger Logger => Mod.Logger;
    private ICoreClientAPI? Capi { get; set; }

    public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        base.StartClientSide(api);
        TryLoadConfig(api);
        Capi = api;
        _entityParticleSystem = api.ModLoader.GetModSystem<EntityParticleSystem>();
        if (_entityParticleSystem == null)
        {
            Logger.Error("Couldn't find entity particle system. Something is very wrong :3");
            return;
        }
        _entityParticleSystem.OnSimTick += OnSimTick;
    }
    
    public override void AssetsFinalize(ICoreAPI api)
    {
        foreach (var collObj in api.World.Collectibles.Where(c => c?.Code is not null))
        {
            var codeString = collObj.Code.ToString();
            if (WildcardUtil.Match(Config.RotCodeRegexSelector, codeString))
            {
                _rottenStacks.Add(new ItemStack(collObj));
            }
        }
    }
    #endregion
    #region Config
    private const string ConfigName = "LordOfTheFlies.json";
    private ClientConfig Config { get; set; } = new();
    private class ClientConfig
    {
        public string RotCodeRegexSelector { get; set; } = "game:rot";
        public float FlySpawnMinTemperature { get; set; } = 10.0f;
        public float FlySpawnMaxTemperature { get; set; } = 50.0f;
        public int MaxExtraFlyCloudCount { get; set; } = 200;
        public int MaxFlyCloudSpawnPerSimTick { get; set; } = 6;
        public int MinFlyCountPerCloud { get; set; } = 10;
    }
    private void TryLoadConfig(ICoreClientAPI api)
    {
        try
        {
            Config = api.LoadModConfig<ClientConfig>(ConfigName);
            if (Config == null)
            {
                Config = new ClientConfig();
                Mod.Logger.VerboseDebug("Config file not found, creating a new one...");
            }
            api.StoreModConfig(Config, ConfigName);
        }
        catch (Exception ex)
        {
            Mod.Logger.Error("Failed to load config, you probably made a typo:");
            Mod.Logger.Error(ex);
            Config = new ClientConfig();
        }
    }
    #endregion
    #region Particle System

    private const string FlyEntityParticleKey = "matinggnats";
    private static readonly Random Random = new();
    private EntityParticleSystem? _entityParticleSystem;
    private float _accumulator;
    private void OnSimTick(float dt)
    {
        _accumulator += dt;
        if (Capi == null) return;
        if (_accumulator <= 0.5) return;
        _accumulator = 0.0f;
        var entityPos = Capi.World.Player.Entity.Pos;
        if (entityPos.Dimension != 0) return;
        var climateAt = Capi.World.BlockAccessor.GetClimateAt(entityPos.AsBlockPos);
        SpawnMatingGnatsSwarm(Capi, entityPos, climateAt);
    }
    private void SpawnMatingGnatsSwarm(ICoreClientAPI capi, EntityPos pos, ClimateCondition climate)
    {
        var entityParticleSystem = capi.ModLoader.GetModSystem<EntityParticleSystem>();
        if (climate.Temperature < Config.FlySpawnMinTemperature && climate.Temperature > Config.FlySpawnMaxTemperature)
            return;
        // Config.MaxExtraFlyCloudCount more than vanilla supported count (200), to ensure some always get spawned
        const int vanillaFlyCloudCap = 200;
        var flyCloudCap = vanillaFlyCloudCap + Config.MaxExtraFlyCloudCount;
        if (entityParticleSystem?.Count[FlyEntityParticleKey] > flyCloudCap) return;
        const int loopCountCap = 100;
        var found = 0;
        for (var i = 0; i < loopCountCap && found < Config.MaxFlyCloudSpawnPerSimTick; ++i)
        {
            var xPos = pos.X + (Random.NextDouble() - 0.5) * 24;
            var yPos = pos.Y + (Random.NextDouble() - 0.5) * 24;
            var zPos = pos.Z + (Random.NextDouble() - 0.5) * 24;
            if (pos.HorDistanceTo(new EntityPos(xPos, yPos, zPos)) < 2.0) continue;
            var blockPos = new BlockPos((int)xPos, (int)yPos, (int)zPos);
            if (!DoesContainRottenStuff(capi, blockPos)) continue;
            var cohesion = (float) GameMath.Max(Random.NextDouble() * 1.1, 0.20) / 2.5f;
            var spawnCount = Config.MinFlyCountPerCloud + Random.Next(21);
            for (var j = 0; j < spawnCount; ++j)
            {
                entityParticleSystem?.SpawnParticle(new EntityParticleMatingGnats(capi, cohesion,
                    xPos + 0.5, yPos + Random.NextDouble() + 0.5, zPos + 0.5));
            }
            ++found;
        }
    }

    #endregion ParticleSystem
    #region Helpers
    private readonly List<ItemStack> _rottenStacks = [];
    private bool DoesContainRottenStuff(ICoreClientAPI capi, BlockPos blockPos)
    {
        var block = capi.World.BlockAccessor.GetBlock(blockPos);
        return block.GetInterface<IBlockEntityContainer>(capi.World, blockPos) is { } blockEntityContainer &&
               DoesContainRottenStuff(blockEntityContainer);
    }
    private bool DoesContainRottenStuff(IBlockEntityContainer blockEntityContainer)
    {
        return blockEntityContainer.Inventory.Any(DoesContainRottenStuff);
    }
    private bool DoesContainRottenStuff(ItemSlot itemSlot)
    {
        if (itemSlot.Empty || itemSlot.Itemstack == null) return false;
        return _rottenStacks.Any(stack => stack.Collectible.Satisfies(stack, itemSlot.Itemstack));
    }
    #endregion
}