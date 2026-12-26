using System.Reflection;
using System.Text.Json;
using MoreBotsServer;
using MoreBotsServer.Interop;
using MoreBotsServer.Models;
using MoreBotsServer.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using Range = SemanticVersioning.Range;
using Path = System.IO.Path;
using SPTarkov.Server.Core.Utils.Json;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers.InRaid;
using SPTarkov.Server.Core.Services.InRaid;
using SPTarkov.Server.Core.Services.Profile;

namespace Ghosts.Server;

public record ModMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.louies.ghosts";
    public string Name { get; init; } = "Ghosts";
    public string Author { get; init; } = "Louies Development";
    public List<string>? Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = new(1, 0, 0);
    public Range SptVersion { get; init; } = new("~4.1.6");
    public List<string>? Incompatibilities { get; init; }
    public Dictionary<string, Range>? ModDependencies { get; init; } = new()
    {
        { "com.morebotsapi.tacticaltoaster", new Range("~2.1.1") },
        { "me.sol.sain", new Range("~4.5.0") },
        { "com.wtt.contentbackport", new Range("~2.0.4") },
        { "com.crackbone.artem-wtt", new Range(">=0.0.1") }
    };
    public string? Url { get; init; }
    public string License { get; init; } = "MIT";
    public bool HasPrepatcher { get; init; } = false;
}

public static class Squad
{
    public static readonly (int Id, string Key, string Label)[] Members =
    [
        (961058, "bossKeegan", "GHOST"),
        (961059, "followerElias", "Ghost"),
        (961060, "followerMerrick", "Ghost"),
        (961061, "followerHesh", "Ghost"),
        (961062, "followerLogan", "Ghost"),
        (961063, "followerKick", "Ghost"),
        (961064, "followerAlex", "Ghost")
    ];
}

[Injectable(TypePriority = OnLoadOrder.Preload + 2)]
public sealed class GhostSain(SainInteropRegistration sain) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (id, key, name) in Squad.Members)
        {
            sain.RegisterBotType(new MoreBotsSainBotTypeRegistration
            {
                WildSpawnType = id,
                BotDbKey = key,
                Name = $"Ghost {key}",
                Section = name,
                DifficultyModifier = 1.0f,
                BrainsToApply = ["PMC"],
                LayersToRemove = ["Request", "PmcBear", "PmcUsec", "StationaryWS"]
            });
        }
        return Task.CompletedTask;
    }
}

[Injectable(InjectionType = InjectionType.Singleton, TypePriority = MoreBotsServer.MoreBotsLoadOrder.LoadBots)]
public sealed class GhostLoad(MoreBotsAPI moreBots, MoreBotsCustomBotTypeService types, LocaleTable localeTable) : IOnLoad
{
    public async Task OnLoadAsync(CancellationToken cancellationToken)
    {
        await moreBots.LoadBots(Assembly.GetExecutingAssembly());
        types.AddCustomWildSpawnTypeNames(Squad.Members.ToDictionary(m => m.Id, m => m.Key));

        foreach (var lazyLocale in localeTable.Global.Values)
        {
            lazyLocale.AddTransformer(data =>
            {
                if (data != null)
                {
                    data["ScavRole/GHOST"] = "Ghost";
                    data["ScavRole/Ghost"] = "Ghost";
                }
                return data;
            });
        }
    }
}


[Injectable(InjectionType = InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 100)]
public sealed class GhostSetup(
    BotTable bots,
    TemplateTable templates,
    LocaleTable locales,
    WeatherHelper weatherHelper,
    ProfileActivityService profileActivity,
    ISptLogger<GhostSetup> logger) : IOnLoad
{
    private const string Exfil = "5e00c1ad86f774747333222c";

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        foreach (var (_, key, _) in Squad.Members)
        {
            if (!bots.Types.TryGetValue(key.ToLowerInvariant(), out var bot) || bot is null)
            {
                logger.Error($"[GHOSTS] {key}.json did not load, no spawns added.");
                return Task.CompletedTask;
            }

            CheckWeapons(key, bot.BotInventory, EquipmentSlots.FirstPrimaryWeapon);
            CheckWeapons(key, bot.BotInventory, EquipmentSlots.Holster);
            if (key == "bossKeegan") UseBlackHeadset(bot.BotInventory);
        }

        var folder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!;
        var chances = JsonSerializer.Deserialize<Dictionary<string, double>>(
            File.ReadAllText(Path.Combine(folder, "db", "spawns.json")))!;

        NightSpawnPatch.Chances = new Dictionary<string, double>(chances, StringComparer.OrdinalIgnoreCase);
        NightSpawnPatch.Weather = weatherHelper;
        NightSpawnPatch.Activity = profileActivity;
        NightSpawnPatch.Log = message => logger.Info(message);
        new NightSpawnPatch().Enable();
        return Task.CompletedTask;
    }

    private string Name(MongoId id) =>
        locales.Global["en"].Value!.TryGetValue($"{id} Name", out var n) ? n : id.ToString();

    private void UseBlackHeadset(BotTypeInventory inventory)
    {
        var helmet = templates.Items[new MongoId(Exfil)];
        var fits = helmet.Properties?.Slots?
            .FirstOrDefault(s => s.Name == "mod_equipment_000")?.Properties?.Filters?.FirstOrDefault()?.Filter;
        var black = fits?
            .Where(id => Name(id).Contains("ComTac V ", StringComparison.OrdinalIgnoreCase)
                         && Name(id).Contains("Black", StringComparison.OrdinalIgnoreCase)
                         && templates.Items.ContainsKey(id))
            .Cast<MongoId?>()
            .FirstOrDefault();

        if (black is MongoId found)
        {
            inventory.Mods[new MongoId(Exfil)]["mod_equipment_000"] = [found];
            logger.Info($"[GHOSTS] Keegan headset: {Name(found)}");
            return;
        }
        logger.Warning("[GHOSTS] No black ComTac V fits the EXFIL, using OD Green.");
    }

    private void CheckWeapons(string who, BotTypeInventory inventory, EquipmentSlots slot)
    {
        var weapons = inventory.Equipment[slot];
        foreach (var id in weapons.Keys.ToList())
        {
            var parts = new List<MongoId> { id };
            for (var i = 0; i < parts.Count; i++)
            {
                if (inventory.Mods.TryGetValue(parts[i], out var slots))
                {
                    parts.AddRange(slots.Values.SelectMany(v => v));
                }
            }

            var missing = parts.Where(p => !templates.Items.ContainsKey(p)).Distinct().ToList();
            if (missing.Count > 0)
            {
                weapons.Remove(id);
                logger.Error($"[GHOSTS] {who} weapon {Name(id)} removed, parts not loaded: {string.Join(", ", missing)}");
                continue;
            }

            var props = templates.Items[id].Properties!;
            var caliber = props.AmmoCaliber ?? "";
            if (!inventory.Ammo.ContainsKey(caliber) && props.DefAmmo.HasValue)
            {
                inventory.Ammo[caliber] = new Dictionary<MongoId, double> { { props.DefAmmo.Value, 1 } };
            }
            logger.Info($"[GHOSTS] {who} weapon OK: {Name(id)} ({caliber})");
        }
    }
}

public sealed class NightSpawnPatch : AbstractPatch
{
    public static Dictionary<string, double> Chances = new();
    public static WeatherHelper? Weather;
    public static ProfileActivityService? Activity;
    public static Action<string>? Log;

    public NightSpawnPatch() : base(nameof(NightSpawnPatch)) { }

    protected override MethodBase? GetTargetMethod() =>
        typeof(LocationLifecycleService).GetMethod(nameof(LocationLifecycleService.GenerateLocationAndLoot));

    [PatchPostfix]
    private static void Postfix(MongoId sessionId, string name, LocationBase __result)
    {
        if (!Chances.TryGetValue(name, out var chance) || __result?.BossLocationSpawn is null) return;

        var raid = Activity?.GetProfileActivityRaidData(sessionId)?.RaidConfiguration;
        if (raid is null || Weather is null || !Weather.IsNightTime(raid.TimeVariant, name))
        {
            Log?.Invoke($"[GHOSTS] {name}: daytime raid, no Ghosts.");
            return;
        }

        var zones = string.Join(",", (__result.OpenZones ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(z => !z.Contains("snipe", StringComparison.OrdinalIgnoreCase)));
        if (zones.Length == 0) return;

        __result.BossLocationSpawn.Add(new BossLocationSpawn
        {
            SptId = "louies-ghosts",
            BossName = "bossKeegan",
            BossChance = chance,
            BossDifficulty = "normal",
            BossEscortAmount = "1",
            BossEscortDifficulty = "normal",
            BossEscortType = "followerElias",
            Supports = Squad.Members.Skip(1).Select(m => new BossSupport
            {
                BossEscortType = m.Key,
                BossEscortDifficulty = new ListOrT<string>(new List<string> { "normal" }, null),
                BossEscortAmount = "1"
            }).ToList(),
            BossZone = zones,
            IsBossPlayer = false,
            IsRandomTimeSpawn = false,
            Time = -1,
            Delay = 0,
            TriggerId = "",
            TriggerName = "",
            ForceSpawn = false,
            IgnoreMaxBots = true,
            SpawnMode = ["regular", "pve"]
        });
        Log?.Invoke($"[GHOSTS] {name}: night raid, {chance}% spawn chance.");
    }
}
