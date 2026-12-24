using InventorySystem.Items;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.IO;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Features.Wrappers;
using LabApi.Loader;
using LabApi.Loader.Features.Plugins;
using MEC;
using PlayerStatsSystem;
using PlayerRoles;
using Qlz.Model;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace Qlz;

public sealed class QlzPlugin : Plugin
#if ROUND_MODE_API
    , RoundModeApi.ICabinet
#endif
{
#if ROUND_MODE_API
    private IDisposable? cabinetRegistration;
#endif
    public static QlzPlugin? Instance { get; private set; }
    public override string Name => "SCP-294？";
    public override string Description => "地表 SCP-294 搞怪饮料机。";
    public override string Author => "星河梦影开发组";
    public override Version Version => new(0, 8, 0);
    public override Version RequiredApiVersion => new(LabApiProperties.CompiledVersion);

    public const string ConfigFileName = "config.yml";

    // Only OperationalConfig crosses the YAML boundary; gameplay numbers are in Tuning.
    public Config Config { get; private set; } = new();

    public override void LoadConfigs()
    {
        // LabAPI's TryLoadConfig rewrites the file on every read. Read in place so operator comments and keys stay untouched.
        OperationalConfig? overrides;
        if (!File.Exists(this.GetConfigPath(ConfigFileName)))
        {
            overrides = new OperationalConfig();
            if (!this.TrySaveConfig(overrides, ConfigFileName))
                Logger.Warn($"[SCP-294?] Could not write the default {ConfigFileName}.");
        }
        else if (!this.TryReadConfig(ConfigFileName, out overrides))
        {
            Logger.Error($"[SCP-294?] Cannot read {ConfigFileName}. Fix the YAML to enable the machine.");
            Config = new Config { IsEnabled = false };
            return;
        }

        Config = OperationalConfig.ResolveOrDefault(overrides);
    }

    private DrinkRolls lottery = null!;
    private readonly Dictionary<ushort, Drink> drinks = new();
    private readonly HashSet<ushort> dispensedBottles = new();
    private readonly Dictionary<int, float> nextUse = new();
    private readonly LifeBottleQuota bottleQuota = new();
    private readonly ReinforcementForces forces = new();
    private const string BottleLimitMessage = "<color=#FFD447>本条生命已经领过一瓶饮料啦，下条生命再来品尝吧！</color>";
    private readonly Dictionary<int, BuffState> buffs = new();
    private DrinkMachineModel? machine;
    private CabinetAudio? cabinetAudio;
    private bool machineShattered;
    private EventCabinet? eventCabinet;
    private CoroutineHandle tick;
    private float spawnAt = float.PositiveInfinity;

    private sealed class BuffState
    {
        public Drink Drink;
        public float EndAt;
        public float BaseMaxHealth;
        public float BaseMaxHume;
        public float BaseHume;
        public Vector3 BaseScale;
        public readonly HashSet<ushort> ModifiedWeapons = new();
        public readonly Dictionary<ushort, VirtualMagazine> VirtualMagazines = new();
        public DrinkTimeline? Timeline;
        public MeteorMotion? Motion;
        public JiahaoAudio? Music;
        public string HolderName = string.Empty;
        public bool Restoring;
        public bool QiaoLeZiCardiac;
        public bool JiahaoFallbackEffects;
        public AhpProcess? Ahp;
        public bool AheadDebuffApplied;
        public bool BacklashHeld;
        public int LifeId;
        public readonly Dictionary<CustomPlayerEffects.StatusEffectBase, (byte Intensity, float EndAt)> Effects = new();
    }

    private BuffSystem.BuffScope? panel;

    public override void Enable()
    {
        Instance = this;
        if (!Config.IsEnabled)
        {
            Logger.Info("[SCP-294?] Disabled by config.");
            return;
        }

        Hints.Reset();
        panel = BuffSystem.BuffApi.Acquire("SCP-294");
        lottery = DrinkRolls.CreateDefault();
        forces.Enable();
        PlayerEvents.SearchingToy += OnSearchingToy;
        PlayerEvents.SearchedToy += OnSearchedToy;
        PlayerEvents.UsingItem += OnUsingItem;
        PlayerEvents.UsedItem += OnUsedItem;
        PlayerEvents.ChangingItem += OnChangingItem;
        PlayerEvents.DroppingItem += OnDroppingItem;
        PlayerEvents.Hurting += OnHurting;
        PlayerEvents.UpdatingEffect += OnUpdatingEffect;
        PlayerEvents.ReloadedWeapon += OnReloadedWeapon;
        PlayerEvents.ShotWeapon += OnShotWeapon;
        PlayerEvents.Left += OnLeft;
        PlayerEvents.ChangedRole += OnChangedRole;
        PlayerRoleManager.OnServerRoleSet += OnServerRoleSet;
        PlayerEvents.Death += OnDeath;
        ServerEvents.RoundStarted += OnRoundStarted;
        ServerEvents.RoundRestarted += OnRoundReset;
        ServerEvents.WaitingForPlayers += OnRoundReset;
        tick = Timing.RunCoroutine(Tick());
        JiahaoAudio.Preload(MusicPath);
#if ROUND_MODE_API
        cabinetRegistration = RoundModeApi.RoundModes.Provide<RoundModeApi.ICabinet>(this);
#endif
        if (Config.SpawnOnRoundStart && Round.IsRoundInProgress)
            spawnAt = Time.realtimeSinceStartup + Math.Max(0f, Config.SpawnDelay - (float)Round.Duration.TotalSeconds);
        Logger.Info("[SCP-294?] Loaded. Use scp294 spawn to place the custom coffee machine.");
    }

    public override void Disable()
    {
#if ROUND_MODE_API
        cabinetRegistration?.Dispose();
        cabinetRegistration = null;
#endif
        Timing.KillCoroutines(tick);
        PlayerEvents.SearchingToy -= OnSearchingToy;
        PlayerEvents.SearchedToy -= OnSearchedToy;
        PlayerEvents.UsingItem -= OnUsingItem;
        PlayerEvents.UsedItem -= OnUsedItem;
        PlayerEvents.ChangingItem -= OnChangingItem;
        PlayerEvents.DroppingItem -= OnDroppingItem;
        PlayerEvents.Hurting -= OnHurting;
        PlayerEvents.UpdatingEffect -= OnUpdatingEffect;
        PlayerEvents.ReloadedWeapon -= OnReloadedWeapon;
        PlayerEvents.ShotWeapon -= OnShotWeapon;
        PlayerEvents.Left -= OnLeft;
        PlayerEvents.ChangedRole -= OnChangedRole;
        PlayerRoleManager.OnServerRoleSet -= OnServerRoleSet;
        PlayerEvents.Death -= OnDeath;
        ServerEvents.RoundStarted -= OnRoundStarted;
        ServerEvents.RoundRestarted -= OnRoundReset;
        ServerEvents.WaitingForPlayers -= OnRoundReset;
        forces.Disable();
        eventCabinet = null;
        ClearMachine();
        spawnAt = float.PositiveInfinity;
        foreach (BuffState state in buffs.Values) state.Music?.Stop();
        JiahaoAudio.Shutdown();
        foreach (Player player in Player.List)
        {
            if (buffs.TryGetValue(player.PlayerId, out BuffState state) && player.LifeId == state.LifeId)
                RestoreBase(player, state);
            Hints.Clear(player);
        }
        Hints.ClearAll();
        panel?.Dispose();
        panel = null;
        drinks.Clear();
        dispensedBottles.Clear();
        buffs.Clear();
        nextUse.Clear();
        bottleQuota.Reset();
        Instance = null;
    }

    /// <summary>
    /// Another plugin's scripted event breaks the cabinet: its music stops, its undrunk bottles are reclaimed, and it
    /// stays broken (or never spawns) for the rest of the round. Called by ReinforcementsSystem when Strike Group II lands.
    /// </summary>
    public void ShatterCabinets()
    {
        if (machineShattered || eventCabinet != null) return;
        machineShattered = true;
        spawnAt = float.PositiveInfinity;
        cabinetAudio?.Dispose();
        cabinetAudio = null;
        ReclaimDispensedBottles();
        if (machine == null || machine.IsDestroyed) return;
        machine.Shatter();
        Logger.Info("[SCP-294] Cabinet shattered by another plugin.");
    }

    private void ReclaimDispensedBottles()
    {
        // 序列号随瓶子转手、掉落而保留，只回收机器实际发出的那一瓶。
        bool FromCabinet(Item item) => item.Type == ItemType.SCP207 && dispensedBottles.Contains(item.Serial);
        foreach (Player player in Player.List)
        {
            if (player.CurrentItem is { } held && FromCabinet(held)) ClearItemHud(player);
            foreach (Item bottle in player.Items.Where(FromCabinet).ToArray())
                player.RemoveItem(bottle);
        }
        foreach (Pickup bottle in Pickup.List.Where(p => p.Type == ItemType.SCP207 && dispensedBottles.Contains(p.Serial)).ToArray())
            bottle.Destroy();
        dispensedBottles.Clear();
        drinks.Clear();
    }

    internal string SpawnCommand()
    {
        if (machineShattered) return "SCP-294 饮料机已损毁，本回合无法重新生成。";
        SpawnMachine();
        return machine == null ? "SCP-294 饮料机生成失败。" : $"SCP-294 饮料机已生成：{machine.Position}";
    }

    internal string ClearCommand()
    {
        ClearMachine();
        return "SCP-294 饮料机已清除。";
    }

    internal bool BuffsAvailable => Config.IsEnabled;

    internal string GiveBuff(Player player, BuffGrant grant)
    {
        string prefix = $"{player.Nickname}({player.PlayerId})：";
        if (grant.Drink == Drink.Sunshine) return prefix + (forces.TryGrantSunshine(player) ? "已给予阳光饮料。" : "阳光饮料不可用或背包已满。");
        if (grant.Drink == Drink.Scp207)
            return prefix + (player.IsInventoryFull || player.AddItem(ItemType.SCP207) == null
                ? "背包已满，无法给予普通SCP-207。" : "已给予普通SCP-207，按原生流程饮用。");
        ApplyDrink(player, grant.Drink, grant.Duration, grant.Branch);
        return prefix + (player.IsAlive ? GetBuffDescription(player) : "已触发嘉豪失败分支，玩家死亡。");
    }

    internal string ClearBuff(Player player)
    {
        if (!buffs.TryGetValue(player.PlayerId, out BuffState state))
            return $"{player.Nickname}({player.PlayerId})：没有饮料 Buff。";
        buffs.Remove(player.PlayerId);
        if (player.IsAlive && player.LifeId == state.LifeId) RestoreBase(player, state);
        else state.Music?.Stop();
        ClearBuffHud(player);
        Notice(player, $"<color=#CCCCCC>{DrinkName(state.Drink)}效果已被管理员清除</color>", 3f);
        return $"{player.Nickname}({player.PlayerId})：已清除 {DrinkName(state.Drink)}。";
    }

    internal string GetBuffStatus(Player player) => $"{player.Nickname}({player.PlayerId})：{GetBuffDescription(player)}";

    private string GetBuffDescription(Player player)
    {
        if (!buffs.TryGetValue(player.PlayerId, out BuffState state) || !player.IsAlive || player.LifeId != state.LifeId)
            return "没有饮料 Buff。";
        if (state.AheadDebuffApplied) return BuffLabel.Timed("遥遥领先（GOC 卡脖子）", state.EndAt - Time.realtimeSinceStartup);
        if (state.BacklashHeld) return DrinkName(state.Drink) + "（待反噬）";
        string phase = state.Drink == Drink.QiaoLeZi ? (state.QiaoLeZiCardiac ? "（心脏骤停）" : "（加速）") :
            state.Drink == Drink.CompoundV && state.Timeline?.Backlash == true ? "（反噬）" : string.Empty;
        return BuffLabel.Timed(DrinkName(state.Drink), state.EndAt - Time.realtimeSinceStartup) + phase;
    }

    private void OnRoundStarted()
    {
        machineShattered = false;
        bottleQuota.Reset();
        // The event may have placed its cabinet earlier in this same RoundStarted dispatch.
        if (eventCabinet != null) return;
        ClearMachine();
        spawnAt = Config.SpawnOnRoundStart ? Time.realtimeSinceStartup + Math.Max(0f, Config.SpawnDelay) : float.PositiveInfinity;
    }
    private void OnRoundReset()
    {
        eventCabinet = null;
        machineShattered = false;
        spawnAt = float.PositiveInfinity;
        foreach (BuffState state in buffs.Values) state.Music?.Stop();
        JiahaoAudio.StopAll();
        foreach (Player player in Player.List)
            if (buffs.TryGetValue(player.PlayerId, out BuffState state) && player.LifeId == state.LifeId)
                RestoreBase(player, state);
        Hints.ClearAll();
        ClearMachine(); buffs.Clear(); drinks.Clear(); dispensedBottles.Clear(); nextUse.Clear();
        bottleQuota.Reset();
    }

#if ROUND_MODE_API
    // An older owner cannot clear a later round's cabinet.
    IDisposable? RoundModeApi.ICabinet.Place(Vector3 position, Quaternion rotation)
    {
        if (!Config.IsEnabled || eventCabinet != null) return null;
        var lease = new EventCabinet(this, position, rotation);
        eventCabinet = lease;
        spawnAt = float.PositiveInfinity;
        machineShattered = false;
        SpawnMachine();
        // Physics may not have published the room floor on the round-start frame.
        // Retry once, keeping the lease even on failure so the surface timer stays off.
        if (machine == null) spawnAt = Time.realtimeSinceStartup + 1f;
        return lease;
    }

#endif
    private sealed class EventCabinet(QlzPlugin owner, Vector3 position, Quaternion rotation) : IDisposable
    {
        internal Vector3 Position { get; } = position;
        internal Quaternion Rotation { get; } = rotation;

        public void Dispose()
        {
            if (!ReferenceEquals(owner.eventCabinet, this)) return;
            owner.eventCabinet = null;
            owner.spawnAt = float.PositiveInfinity;
            owner.ClearMachine();
            if (owner.Config.SpawnOnRoundStart && Round.IsRoundInProgress)
                owner.spawnAt = Time.realtimeSinceStartup +
                    Math.Max(0f, owner.Config.SpawnDelay - (float)Round.Duration.TotalSeconds);
        }
    }

    private void SpawnMachine()
    {
        ClearMachine();
        Vector3 position = eventCabinet?.Position ?? Config.MachinePosition;
        // Preserve custom positions. Migrate only the exact default from the previous Surface.
        if (eventCabinet == null && position.Equals(new Vector3(63f, 292f, -51f))) position = Qlz.Config.SpawnRoadPosition;
        Quaternion rotation = eventCabinet?.Rotation ?? Quaternion.Euler(Config.MachineRotation);
        DrinkMachineModel? spawned = null;
        try
        {
            spawned = DrinkMachineModel.Spawn(position, rotation, Config.MachineScale, () =>
            {
                if (eventCabinet != null || machineShattered || !ReferenceEquals(machine, spawned) || spawned!.IsDestroyed) return;
                cabinetAudio = CabinetAudio.Start(spawned.SpeakerPosition, Config.MachineMusicRadius, Config.MachineMusicVolume);
                if (Config.SpawnBroadcastDuration == 0) return;
                string notice = position.Equals(Qlz.Config.SpawnRoadPosition) ? "地表出生点 · SCP-294 已开放" : "SCP-294 已开放";
                foreach (Player player in Player.ReadyList)
                    if (!player.IsDummy && !player.HasEffect<CustomPlayerEffects.MouseLock>())
                        Hints.Show(player, "opening", $"<color=#D8E7DF>{notice}</color>", 106f, 24, Config.SpawnBroadcastDuration);
            });
            machine = spawned;
        }
        catch (Exception ex)
        {
            Logger.Error("[SCP-294?] Machine spawn failed: " + ex);
            return;
        }

        Logger.Info($"[SCP-294?] Custom machine spawning at {machine.Position} scale={Config.MachineScale}, static toys={machine.ToyCount}.");
    }

    private void ClearMachine()
    {
        cabinetAudio?.Dispose();
        cabinetAudio = null;
        machine?.Dispose();
        machine = null;
    }

    private void Dispense(Player player)
    {
        if (!player.IsAlive || !player.IsHuman || player.IsInventoryFull) return;
        // Recheck at progress completion so a second pending interaction or a role change cannot dispense.
        if (TryGetForceRefusal(player, out string refusal))
        {
            Notice(player, refusal, 4f);
            return;
        }
        if (!bottleQuota.CanReceive(player.PlayerId, player.LifeId))
        {
            Notice(player, BottleLimitMessage, 3f);
            return;
        }
        float now = Time.realtimeSinceStartup;
        if (nextUse.TryGetValue(player.PlayerId, out float ready) && ready > now)
        {
            Notice(player, $"<color=#FFD34D>饮料机还在冷却：{ready - now:0.0} 秒</color>", 2f);
            return;
        }
        Drink drink = lottery.Pick(UnityEngine.Random.Range(0, DrinkRolls.Tickets));
        if (drink == Drink.Sunshine && TryDispenseSunshine(player))
        {
            bottleQuota.RecordReceived(player.PlayerId, player.LifeId);
            nextUse[player.PlayerId] = now + Config.PersonalCooldown;
            Notice(player, "<color=#FFD447>你获得了：阳光饮料</color>\n七成概率获得振奋与日光抗性，三成概率化为血肉。");
            Logger.Info($"[SCP-294?] {player.Nickname} received Sunshine through ReinforcementsSystem.");
            return;
        }
        if (drink == Drink.Sunshine) drink = Drink.Scp207;
        Item? item = player.AddItem(ItemType.SCP207);
        if (item == null)
        {
            Notice(player, "<color=#FF6969>你的背包没有空间，饮料机拒绝出货。</color>");
            return;
        }
        // Ordinary bottles remain entirely native, including use, healing and stacking.
        dispensedBottles.Add(item.Serial);
        if (drink != Drink.Scp207) drinks[item.Serial] = drink;
        bottleQuota.RecordReceived(player.PlayerId, player.LifeId);
        nextUse[player.PlayerId] = now + Config.PersonalCooldown;
        string heldIntro = drink == Drink.Scp207 ? string.Empty : " · 手持可查看介绍";
        Notice(player, $"<color=#FFD447>你获得了：{DrinkName(drink)}</color>\n<color=#CCCCCC>{DrinkIntro(drink)}{heldIntro}</color>");
        Logger.Info($"[SCP-294?] {player.Nickname} received {drink} serial={item.Serial}.");
    }

    private bool TryDispenseSunshine(Player player)
    {
        // 增援插件同步发放阳光饮料，但只返回成功标志。发放前已有的瓶子不属于这次领取。
        var existing = new HashSet<ushort>(player.Items.Select(item => item.Serial));
        if (!forces.TryGrantSunshine(player)) return false;
        foreach (Item item in player.Items)
            if (item.Type == ItemType.SCP207 && !existing.Contains(item.Serial))
                dispensedBottles.Add(item.Serial);
        return true;
    }

    private void OnUsedItem(PlayerUsedItemEventArgs ev) => dispensedBottles.Remove(ev.UsableItem.Serial);

    private void OnSearchedToy(PlayerSearchedToyEventArgs ev)
    {
        // Native search completion fires only after the progress bar finishes.
        if (!IsMachine(ev.Interactable)) return;
        Hints.Remove(ev.Player, "opening");
        Dispense(ev.Player);
    }

    private bool TryGetForceRefusal(Player player, out string refusal)
    {
        refusal = string.Empty;
        string? forceId = forces.GetForceId(player);
        if (forceId == null || Config.BlockedReinforcementForces == null) return false;
        foreach (KeyValuePair<string, string> blocked in Config.BlockedReinforcementForces)
        {
            if (!string.Equals(blocked.Key, forceId, StringComparison.OrdinalIgnoreCase)) continue;
            refusal = blocked.Value;
            return true;
        }
        return false;
    }

    private bool IsMachine(InteractableToy target) => !machineShattered && machine != null && !machine.IsDestroyed && target.Base == machine.Target.Base;

    private void OnSearchingToy(PlayerSearchingToyEventArgs ev)
    {
        if (!IsMachine(ev.Interactable) || !ev.IsAllowed) return;
        if (TryGetForceRefusal(ev.Player, out string refusal))
        {
            ev.IsAllowed = false;
            Notice(ev.Player, refusal, 4f);
        }
        else if (ev.Player.IsAlive && ev.Player.IsHuman && !bottleQuota.CanReceive(ev.Player.PlayerId, ev.Player.LifeId))
        {
            ev.IsAllowed = false;
            Notice(ev.Player, BottleLimitMessage, 3f);
        }
        else if (!ev.Player.IsAlive || !ev.Player.IsHuman || ev.Player.IsInventoryFull)
        {
            ev.IsAllowed = false;
            Notice(ev.Player, "<color=#FF7777>请留出一个背包空位再领取饮料。</color>", 3f);
        }
        else if (nextUse.TryGetValue(ev.Player.PlayerId, out float ready) && ready > Time.realtimeSinceStartup)
        {
            ev.IsAllowed = false;
            Notice(ev.Player, $"<color=#FFD447>饮料机冷却：{ready - Time.realtimeSinceStartup:0.0} 秒</color>", 2f);
        }
    }

    private void OnUsingItem(PlayerUsingItemEventArgs ev)
    {
        if (IsMeteor(ev.Player)) { ev.IsAllowed = false; return; }
        if (!ev.IsAllowed || ev.UsableItem == null || !drinks.TryGetValue(ev.UsableItem.Serial, out Drink drink)) return;
        ev.IsAllowed = false;
        Player player = ev.Player;
        if (!player.IsAlive) return;
        dispensedBottles.Remove(ev.UsableItem.Serial);
        drinks.Remove(ev.UsableItem.Serial);
        player.RemoveItem(ev.UsableItem);
        ClearItemHud(player);
        ApplyDrink(player, drink);
    }

    private void ApplyDrink(Player player, Drink drink, float? duration = null, BuffBranch branch = BuffBranch.Random)
    {
        switch (drink)
        {
            case Drink.QiaoLeZi: ApplyQiaoLeZi(player, duration, branch); break;
            case Drink.SixtySeven: ApplySixtySeven(player, duration ?? Tuning.SixtySevenDuration); break;
            case Drink.Ahead: ApplyAhead(player, duration ?? Tuning.AheadDuration); break;
            case Drink.Vodka: ApplyVodka(player, duration ?? Tuning.VodkaDuration); break;
            case Drink.CompoundV: ApplyCompoundV(player, duration ?? Tuning.CompoundVDuration); break;
            case Drink.Meteor: ApplyMeteor(player, duration ?? Tuning.MeteorDuration); break;
            case Drink.Jiahao: ApplyJiahao(player, duration ?? Tuning.JiahaoDuration, branch); break;
        }
    }

    private bool IsMeteor(Player player) => buffs.TryGetValue(player.PlayerId, out BuffState state) &&
        state.Drink == Drink.Meteor && player.IsAlive && player.LifeId == state.LifeId;

    private void OnChangingItem(PlayerChangingItemEventArgs ev) { if (IsMeteor(ev.Player)) ev.IsAllowed = false; }
    private void OnDroppingItem(PlayerDroppingItemEventArgs ev) { if (IsMeteor(ev.Player)) ev.IsAllowed = false; }

    private BuffState Capture(Player player, Drink drink, float duration)
    {
        // First edition: one drink buff at a time. Replacing it cleans its HUD and modifiers.
        if (buffs.TryGetValue(player.PlayerId, out BuffState previous))
        {
            if (player.LifeId == previous.LifeId) RestoreBase(player, previous);
            else previous.Music?.Stop();
            ClearBuffHud(player);
        }
        var state = new BuffState
        {
            Drink = drink,
            EndAt = Time.realtimeSinceStartup + duration,
            BaseMaxHealth = player.MaxHealth,
            BaseMaxHume = player.MaxHumeShield,
            BaseHume = player.HumeShield,
            BaseScale = player.Scale,
            LifeId = player.LifeId,
        };
        foreach (var effect in new CustomPlayerEffects.StatusEffectBase?[]
            { player.GetEffect<CustomPlayerEffects.MovementBoost>(), player.GetEffect<CustomPlayerEffects.Slowness>(),
              player.GetEffect<CustomPlayerEffects.DamageReduction>(), player.GetEffect<CustomPlayerEffects.Burned>(),
              player.GetEffect<CustomPlayerEffects.Concussed>(), player.GetEffect<CustomPlayerEffects.Scp207>(),
              player.GetEffect<CustomPlayerEffects.CardiacArrest>(), player.GetEffect<CustomPlayerEffects.Scp1853>(),
              player.GetEffect<CustomPlayerEffects.Poisoned>() })
            if (effect != null)
                state.Effects[effect] = (effect.Intensity,
                    effect.Duration == 0f ? float.PositiveInfinity : Time.realtimeSinceStartup + effect.TimeLeft);
        buffs[player.PlayerId] = state;
        return state;
    }

    private void ApplyQiaoLeZi(Player player, float? requestedDuration, BuffBranch branch)
    {
        bool cardiac = branch == BuffBranch.Secondary || branch == BuffBranch.Random && RollPercent(Tuning.QiaoLeZiCardiacChancePercent);
        float duration = requestedDuration ?? (cardiac ? Tuning.QiaoLeZiCardiacDuration : Tuning.QiaoLeZiDuration);
        BuffState state = Capture(player, Drink.QiaoLeZi, duration);
        state.QiaoLeZiCardiac = cardiac;
        if (cardiac)
        {
            player.EnableEffect<CustomPlayerEffects.CardiacArrest>(1, duration, false);
            Notice(player, "<color=#FF7777>我看你嘴唇发紫是不是心脏不好</color>");
            return;
        }
        player.EnableEffect<CustomPlayerEffects.MovementBoost>(Tuning.QiaoLeZiSpeedBoostPercent, duration, false);
        Notice(player, "<color=#FFD447>你好像获得了某位故人的天赋</color>");
    }

    private void ApplySixtySeven(Player player, float duration)
    {
        Capture(player, Drink.SixtySeven, duration);
        player.MaxHealth = 67f;
        player.Health = 67f;
        player.MaxHumeShield = 67f;
        player.HumeShield = 67f;
        buffs[player.PlayerId].Ahp = player.CreateAhpProcess(67f, 67f, 0f, 1f, duration, true);
        SetAmmoTo67(player, buffs[player.PlayerId]);
        Notice(player, "<color=#FFFFFF>你并不知道这一堆无意义的数字为何存在</color>");
    }

    private void ApplyAhead(Player player, float duration)
    {
        BuffState state = Capture(player, Drink.Ahead, duration);
        state.Timeline = new DrinkTimeline(state.EndAt);
        player.EnableEffect<CustomPlayerEffects.MovementBoost>(Tuning.AheadSpeedBoostPercent, duration, false);
        Notice(player, "<color=#FFD447>遥遥领先，我们继续领先(*°▽°*)八(*°▽°*)♪</color>\n<color=#FF8A8A>我们领先于GOC 67？%，让GOC永远追不上！</color>");
        state.AheadDebuffApplied = false;
    }

    private void ApplyVodka(Player player, float duration)
    {
        Capture(player, Drink.Vodka, duration);
        player.Scale = new Vector3(1.15f, 0.8f, 1.15f);
        player.MaxHealth = 200f;
        player.Health = 200f;
        buffs[player.PlayerId].Ahp = player.CreateAhpProcess(150f, 150f, 0f, 1f, duration, true);
        player.EnableEffect<CustomPlayerEffects.Slowness>(Tuning.VodkaSlownessPercent, duration, false);
        player.EnableEffect<CustomPlayerEffects.DamageReduction>((byte)Math.Round(Tuning.VodkaDamageReductionPercent * 2), duration, false);
        Notice(player, "<color=#D9E8FF>你获得了某位强悍人物的视野</color>");
    }

    private void ApplyCompoundV(Player player, float duration)
    {
        BuffState state = Capture(player, Drink.CompoundV, duration);
        state.Timeline = new DrinkTimeline(state.EndAt);
        player.EnableEffect<CustomPlayerEffects.MovementBoost>(Tuning.CompoundVSpeedBoostPercent, duration, false);
        Notice(player, "<color=#66D9FF>5号化合物入体：祖国人体验卡已到账！</color>");
    }

    private void ApplyMeteor(Player player, float duration)
    {
        BuffState state = Capture(player, Drink.Meteor, duration);
        player.EnableEffect<CustomPlayerEffects.Scp207>(3, duration, false);
        player.EnableEffect<CustomPlayerEffects.MovementBoost>(Tuning.MeteorSpeedBoostPercent, duration, false);
        state.Motion = new MeteorMotion(Time.realtimeSinceStartup);
        Notice(player, $"<color=#FFB766>美味流星，出发！</color>\n<color=#FF7777>{MeteorWarning(duration)}</color>");
    }

    private string MusicPath => Path.IsPathRooted(Config.JiahaoMusicPath) ? Config.JiahaoMusicPath :
        Path.Combine(Path.GetDirectoryName(FilePath) ?? AppDomain.CurrentDomain.BaseDirectory, Config.JiahaoMusicPath);

    private void ApplyJiahao(Player player, float duration, BuffBranch branch)
    {
        if (branch == BuffBranch.Secondary || branch == BuffBranch.Random && !RollPercent(Tuning.JiahaoSuccessChancePercent))
        {
            player.Kill("你凡人的身躯还不足以驾驭这份力量");
            Notice(player, "<color=#ECA0AC>你凡人的身躯，还不足以驾驭</color>\n<color=#FFD700><b>这份力量</b></color>", 5f);
            return;
        }
        BuffState state = Capture(player, Drink.Jiahao, duration);
        state.HolderName = player.Nickname;
        // With the Jiahao plugin installed, the drink is a slightly weaker temporary Jiahao without extra 1853/207 stacks.
        // Without it (or with lending disabled), fall back to mild SCP-1853/207 stacks and the drink's own track.
        bool granted = JiahaoAbilities.TryGrant(player, Tuning.JiahaoAbilitiesDuration, out bool playing);
        if (!granted)
        {
            state.JiahaoFallbackEffects = true;
            player.EnableEffect<CustomPlayerEffects.Scp1853>(1, duration, false);
            player.EnableEffect<CustomPlayerEffects.Scp207>(1, duration, false);
        }
        if (!playing)
            state.Music = JiahaoAudio.Start(player, MusicPath, Config.JiahaoMusicRadius, Config.JiahaoMusicVolume);
        GlobalNotice("<color=#FFD700><b>那个男人？</b></color>\n<color=#D8C8F0>难道又重出江湖了吗</color>", 5f);
    }

    private static bool RollPercent(float chance) =>
        UnityEngine.Random.Range(0, DrinkRolls.Tickets) < chance * 100;

    private void GlobalNotice(string text, float duration = 5f)
    {
        foreach (Player player in Player.ReadyList)
            Hints.Show(player, "global-message", text, 370f, 25, duration);
    }

    // Weapons without reserve ammo (every 3-X, including custom variants) carry a fixed charge budget that their
    // owner sets, so the drink neither refills nor later clamps it.
    private bool FillsTo67(Player player, FirearmItem firearm) =>
        firearm.AmmoType != ItemType.None && !forces.IsLacunaEscapeRevolver(player, firearm);

    private void SetAmmoTo67(Player player, BuffState state)
    {
        foreach (Item item in player.Items)
        {
            if (item is FirearmItem firearm)
            {
                if (state.ModifiedWeapons.Contains(firearm.Serial)) continue;
                if (!FillsTo67(player, firearm)) continue;
                if (!WeaponAmmo67.TryFill(firearm)) continue;
                state.ModifiedWeapons.Add(firearm.Serial);
                if (WeaponAmmo67.UsesVirtualMagazine(firearm)) state.VirtualMagazines[firearm.Serial] = new VirtualMagazine();
                player.SetAmmo(firearm.AmmoType, 67);
            }
        }
    }

    private void OnReloadedWeapon(PlayerReloadedWeaponEventArgs ev)
    {
        if (buffs.TryGetValue(ev.Player.PlayerId, out BuffState state) && state.Drink == Drink.SixtySeven &&
            state.EndAt > Time.realtimeSinceStartup && ev.FirearmItem != null &&
            FillsTo67(ev.Player, ev.FirearmItem))
        {
            // LabAPI raises ReloadedWeapon before clearing the native reload flag.
            if (WeaponAmmo67.TryFill(ev.FirearmItem, reloadCompleted: true))
            {
                state.ModifiedWeapons.Add(ev.FirearmItem.Serial);
                if (WeaponAmmo67.UsesVirtualMagazine(ev.FirearmItem))
                {
                    if (!state.VirtualMagazines.TryGetValue(ev.FirearmItem.Serial, out VirtualMagazine magazine))
                        state.VirtualMagazines[ev.FirearmItem.Serial] = magazine = new VirtualMagazine();
                    magazine.Reload();
                }
                ev.Player.SetAmmo(ev.FirearmItem.AmmoType, 67);
            }
        }
    }

    private void OnShotWeapon(PlayerShotWeaponEventArgs ev)
    {
        if (buffs.TryGetValue(ev.Player.PlayerId, out BuffState state) && state.Drink == Drink.SixtySeven &&
            state.EndAt > Time.realtimeSinceStartup &&
            state.VirtualMagazines.TryGetValue(ev.FirearmItem.Serial, out VirtualMagazine magazine))
            magazine.Shot();
    }

    private void CommitVirtualRefills()
    {
        foreach (var pair in buffs)
        {
            BuffState state = pair.Value;
            if (state.Drink != Drink.SixtySeven || state.EndAt <= Time.realtimeSinceStartup) continue;
            Player? player = Player.Get(pair.Key);
            if (player == null || !player.IsAlive || player.LifeId != state.LifeId) continue;
            foreach (FirearmItem firearm in player.Items.OfType<FirearmItem>())
            {
                if (!state.VirtualMagazines.TryGetValue(firearm.Serial, out VirtualMagazine magazine) || !magazine.RefillPending) continue;
                if (firearm.Base.Modules.OfType<InventorySystem.Items.Firearms.Modules.IReloaderModule>().Any(m => m.IsReloadingOrUnloading)) continue;
                WeaponAmmo67.RefillVirtualMagazine(firearm, magazine.Remaining);
                magazine.RefillCommitted();
            }
        }
    }

    private void OnHurting(PlayerHurtingEventArgs ev)
    {
        if (!ev.IsAllowed) return;
        if (ev.Attacker == null || !buffs.TryGetValue(ev.Attacker.PlayerId, out BuffState state) || state.Drink != Drink.Ahead ||
            state.AheadDebuffApplied || state.EndAt <= Time.realtimeSinceStartup || ev.DamageHandler is not FirearmDamageHandler firearm)
            return;
        firearm.Damage *= 1 + Tuning.AheadFirearmDamageBonusPercent / 100;
    }

    private void OnUpdatingEffect(PlayerEffectUpdatingEventArgs ev)
    {
        if (ev.Intensity == 0 || !buffs.TryGetValue(ev.Player.PlayerId, out BuffState state) || state.Restoring ||
            state.Drink != Drink.Jiahao || !state.JiahaoFallbackEffects ||
            state.EndAt <= Time.realtimeSinceStartup || ev.Player.LifeId != state.LifeId) return;
        if (ev.Effect is CustomPlayerEffects.Scp1853) ev.Intensity = 1;
        // Native 1853 + 207 creates poison. Protect the standalone fallback drink from
        // that automatic conflict, without deleting poison the player already had.
        if (ev.Effect is CustomPlayerEffects.Poisoned) ev.IsAllowed = false;
    }

    private void ExplodeMeteor(Player player, BuffState state)
    {
        Vector3 position = player.Position;
        RestoreBase(player, state);
        buffs.Remove(player.PlayerId);
        ClearBuffHud(player);
        TimedGrenadeProjectile? grenade = TimedGrenadeProjectile.SpawnActive(position, ItemType.GrenadeHE, player, 0);
        if (grenade != null) grenade.FuseEnd();
        else TimedGrenadeProjectile.PlayEffect(position, ItemType.GrenadeHE);
        if (player.IsAlive) player.Kill("美味流星：燃尽了，化作一场自爆");
    }

    private IEnumerator<float> Tick()
    {
        float nextHudUpdate = 0f;
        while (true)
        {
            float now = Time.realtimeSinceStartup;
            CommitVirtualRefills();
            if (now < nextHudUpdate) { yield return Timing.WaitForOneFrame; continue; }
            nextHudUpdate = now + 0.1f;
            Hints.Tick(now);
            if (now >= spawnAt)
            {
                spawnAt = float.PositiveInfinity;
                if (Round.IsRoundInProgress) SpawnMachine();
            }
            foreach (Player player in Player.ReadyList)
            {
                if (!player.IsAlive) { ClearItemHud(player); ClearBuffHud(player); continue; }
                UpdateItemHud(player);
                if (!buffs.ContainsKey(player.PlayerId)) ClearBuffHud(player);
            }
            foreach (var pair in buffs.ToArray())
            {
                Player? player = Player.Get(pair.Key);
                BuffState state = pair.Value;
                if (player == null || !player.IsAlive || player.LifeId != state.LifeId)
                {
                    state.Music?.Stop();
                    if (player != null) Hints.Clear(player);
                    buffs.Remove(pair.Key);
                    continue;
                }
                if (state.Drink == Drink.SixtySeven && state.EndAt > now)
                    SetAmmoTo67(player, state);
                state.Music?.Follow(player);
                // Spawn protection makes the native game refuse the backlash effects, so the phase waits for it to end.
                // The hold lives in this life's buff state, which death and role changes discard.
                state.BacklashHeld = state.Drink == Drink.CompoundV &&
                    CustomPlayerEffects.SpawnProtected.CheckPlayer(player.ReferenceHub) && state.Timeline!.TryHoldBacklash(now);
                if (state.BacklashHeld)
                {
                    state.EndAt = state.Timeline!.EndAt;
                    UpdateBuffHud(player, state, now);
                    continue;
                }
                if (state.Drink == Drink.CompoundV && state.Timeline!.TryStartBacklash(now, Tuning.CompoundVBacklashDuration))
                {
                    state.EndAt = state.Timeline.EndAt;
                    player.DisableEffect<CustomPlayerEffects.MovementBoost>();
                    float left = Math.Max(0.01f, state.EndAt - now);
                    player.EnableEffect<CustomPlayerEffects.Burned>(1, left, false);
                    player.EnableEffect<CustomPlayerEffects.Slowness>(Tuning.CompoundVBacklashSlowness, left, false);
                    player.EnableEffect<CustomPlayerEffects.Concussed>(1, left, false);
                    Notice(player, "<color=#FF7777>体验卡到期，5号化合物开始反噬了！</color>");
                }
                if (state.Drink == Drink.Meteor && (state.EndAt <= now || state.Motion!.ShouldExplode(now, player.Velocity.magnitude, Tuning.MeteorStillSeconds)))
                {
                    ExplodeMeteor(player, state);
                    continue;
                }
                if (state.Drink == Drink.Ahead && state.Timeline!.TryStartBacklash(now, Tuning.AheadBacklashDuration))
                {
                    player.DisableEffect<CustomPlayerEffects.MovementBoost>();
                    state.EndAt = state.Timeline.EndAt;
                    player.EnableEffect<CustomPlayerEffects.Slowness>(Tuning.AheadBacklashSlownessPercent, Math.Max(0.01f, state.EndAt - now), false);
                    player.MaxHealth = Math.Max(1f, state.BaseMaxHealth * Tuning.AheadBacklashMaxHealthPercent / 100);
                    player.Health = Math.Min(player.Health, player.MaxHealth);
                    state.AheadDebuffApplied = true;
                    ClearBuffHud(player);
                    Notice(player, "<color=#FF7777>你被GOC卡脖子了（悲</color>");
                }
                if (state.EndAt <= now)
                {
                    RestoreBase(player, state);
                    buffs.Remove(pair.Key);
                    ClearBuffHud(player);
                    Notice(player, $"<color=#CCCCCC>{DrinkName(state.Drink)}效果已结束</color>", 3f);
                }
                else UpdateBuffHud(player, state, now);
            }
            yield return Timing.WaitForOneFrame;
        }
    }

    private static void RestoreBase(Player player, BuffState state)
    {
        state.Restoring = true;
        state.Music?.Stop();
        if (state.Ahp != null)
        {
            try { player.ServerKillProcess(state.Ahp); } catch { }
            state.Ahp = null;
        }
        player.Scale = state.BaseScale;
        if (state.Drink != Drink.Ahead || state.AheadDebuffApplied)
        {
            player.MaxHealth = state.BaseMaxHealth;
            // Preserve damage taken; returning to a captured HP value would heal on expiry.
            player.Health = Math.Min(player.Health, player.MaxHealth);
        }
        if (state.Drink == Drink.SixtySeven)
        {
            player.MaxHumeShield = state.BaseMaxHume;
            player.HumeShield = Math.Min(state.BaseHume, player.MaxHumeShield);
            foreach (FirearmItem firearm in player.Items.OfType<FirearmItem>())
                if (state.ModifiedWeapons.Contains(firearm.Serial))
                    firearm.StoredAmmo = Math.Min(firearm.StoredAmmo, firearm.MaxAmmo);
        }
        foreach (var pair in state.Effects)
        {
            bool modified = state.Drink == Drink.Vodka && (pair.Key is CustomPlayerEffects.Slowness || pair.Key is CustomPlayerEffects.DamageReduction)
                || state.Drink == Drink.Ahead && (pair.Key is CustomPlayerEffects.MovementBoost || state.AheadDebuffApplied && pair.Key is CustomPlayerEffects.Slowness)
                || state.Drink == Drink.QiaoLeZi && (state.QiaoLeZiCardiac ? pair.Key is CustomPlayerEffects.CardiacArrest : pair.Key is CustomPlayerEffects.MovementBoost)
                || state.Drink == Drink.CompoundV && (pair.Key is CustomPlayerEffects.MovementBoost || state.Timeline!.Backlash &&
                    (pair.Key is CustomPlayerEffects.Burned || pair.Key is CustomPlayerEffects.Slowness || pair.Key is CustomPlayerEffects.Concussed))
                || state.Drink == Drink.Meteor && (pair.Key is CustomPlayerEffects.MovementBoost || pair.Key is CustomPlayerEffects.Scp207)
                || state.Drink == Drink.Jiahao && state.JiahaoFallbackEffects && (pair.Key is CustomPlayerEffects.Scp1853 || pair.Key is CustomPlayerEffects.Scp207 || pair.Key is CustomPlayerEffects.Poisoned);
            if (!modified) continue;
            float left = pair.Value.EndAt - Time.realtimeSinceStartup;
            pair.Key.ServerSetState(left > 0 ? pair.Value.Intensity : (byte)0, float.IsPositiveInfinity(left) ? 0f : Math.Max(0f, left));
        }
    }

    private static string DrinkName(Drink drink) => drink switch
    {
        Drink.Scp207 => "普通SCP-207", Drink.QiaoLeZi => "巧乐兹", Drink.SixtySeven => "67", Drink.Ahead => "遥遥领先", Drink.Vodka => "伏特加",
        Drink.CompoundV => "5号化合物", Drink.Meteor => "美味流星",
        Drink.Jiahao => "嘉豪の圣遗物？",
        _ => throw new ArgumentOutOfRangeException(nameof(drink)),
    };
    private static string DrinkIntro(Drink drink) => drink switch
    {
        Drink.Scp207 => "按原生流程饮用，加速与无尽体力，也要承受生命流失。",
        Drink.QiaoLeZi => "我看你嘴唇发紫是不是心脏不好",
        Drink.SixtySeven => "676767？", Drink.Ahead => "让 GOC 永远追不上！", Drink.Vodka => "某神秘民族的白开水？",
        Drink.CompoundV => "沃特出品，英雄也有保质期。", Drink.Meteor => "把自己变成夜空中最美味的那颗星。",
        Drink.Jiahao => "凡人的身躯，能驾驭这份力量吗？",
        _ => throw new ArgumentOutOfRangeException(nameof(drink)),
    };
    private static string MeteorWarning(float duration) =>
        $"停下超过 {Seconds(Tuning.MeteorStillSeconds)} 秒，或满 {Seconds(duration)} 秒，你就会爆炸身亡";
    // The client draws digits in a thinner font than the Chinese around them, so red ones vanish on light floors.
    private static string Seconds(float value) =>
        $"<color=#FFFFFF><b>{value.ToString("0.##", CultureInfo.InvariantCulture)}</b></color>";
    // Personal notices share BuffSystem's centre lane with every other buff source.
    private void Notice(Player player, string text, float? duration = null) =>
        panel?.Notify(player, text, Math.Max(0.5f, duration ?? Config.HintMessageDuration));

    private void UpdateItemHud(Player player)
    {
        Item? item = player.CurrentItem;
        if (item == null || !drinks.TryGetValue(item.Serial, out Drink drink)) { ClearItemHud(player); return; }
        float y = Config.ItemHintY;
        Hints.Show(player, "item-name", $"<color=#FFD447>{DrinkName(drink)}</color>", y, 26, 0f);
        Hints.Show(player, "item-intro", $"<color=#C8D3E0>{DrinkIntro(drink)}</color>", y + 38f, 22, 0f);
        if (drink == Drink.Meteor)
            Hints.Show(player, "item-detail", $"<color=#FF7777>饮用后{MeteorWarning(Tuning.MeteorDuration)}</color>", y + 72f, 22, 0f);
        else Hints.Remove(player, "item-detail");
    }
    private static void ClearItemHud(Player player)
    {
        Hints.Remove(player, "item-name"); Hints.Remove(player, "item-intro"); Hints.Remove(player, "item-detail");
    }
    /// <summary>The drink is one row of BuffSystem's status panel, with the 67 magazine as its readout line.</summary>
    private void UpdateBuffHud(Player player, BuffState state, float now)
    {
        if (panel == null) return;
        string phase = state.AheadDebuffApplied ? "（反噬）" : state.BacklashHeld ? "（待反噬）" :
            state.Drink == Drink.QiaoLeZi ? (state.QiaoLeZiCardiac ? "（心脏骤停）" : "（加速）") :
            state.Drink == Drink.CompoundV && state.Timeline?.Backlash == true ? "（反噬）" : string.Empty;
        string? detail = player.CurrentItem is FirearmItem firearm && state.VirtualMagazines.TryGetValue(firearm.Serial, out VirtualMagazine magazine)
            ? $"67 弹匣 {magazine.Remaining} / 67" : state.BacklashHeld ? "出生保护结束后开始反噬" : null;
        panel.ShowStatus(player, "drink", new BuffSystem.BuffStatusRow
        {
            Label = DrinkName(state.Drink) + phase, Color = "#FFD447",
            Seconds = state.BacklashHeld ? null : Math.Max(0f, state.EndAt - now), Detail = detail,
        }, out _);
    }
    private void ClearBuffHud(Player player) => panel?.ClearStatus(player, "drink");

    private void OnLeft(PlayerLeftEventArgs ev)
    {
        if (buffs.TryGetValue(ev.Player.PlayerId, out BuffState state)) state.Music?.Stop();
        Hints.Clear(ev.Player); buffs.Remove(ev.Player.PlayerId); nextUse.Remove(ev.Player.PlayerId);
        bottleQuota.Forget(ev.Player.PlayerId);
    }
    private void OnServerRoleSet(ReferenceHub hub, RoleTypeId newRole, RoleChangeReason reason)
    {
        Player? player = Player.Get(hub);
        if (player != null && buffs.TryGetValue(player.PlayerId, out BuffState state) &&
            state.Drink == Drink.Vodka && player.LifeId == state.LifeId)
        {
            // Native role changes retain FPC scale. This event runs after cancellation
            // checks and before replacing the old role, while its scale is still writable.
            player.Scale = state.BaseScale;
        }
    }

    private void OnChangedRole(PlayerChangedRoleEventArgs ev)
    {
        if (buffs.TryGetValue(ev.Player.PlayerId, out BuffState state))
        {
            if (state.Drink == Drink.Jiahao && ev.ChangeReason == RoleChangeReason.Died && state.EndAt > Time.realtimeSinceStartup)
                GlobalNotice($"<color=#D8C8F0><i>真是意犹未尽呐~</i></color>\n<color=#FFD700><b>{EscapeName(state.HolderName)}老师</b></color><color=#DCE5EE>，我可能这辈子也不会忘记你吧</color>", 5f);
            state.Music?.Stop();
        }
        ClearItemHud(ev.Player); ClearBuffHud(ev.Player); buffs.Remove(ev.Player.PlayerId);
    }
    private static string EscapeName(string name) => name.Replace("<", "＜").Replace(">", "＞");
    private void OnDeath(PlayerDeathEventArgs ev)
    {
        if (buffs.TryGetValue(ev.Player.PlayerId, out BuffState state) && ev.Player.LifeId == state.LifeId)
            RestoreBase(ev.Player, state);
        buffs.Remove(ev.Player.PlayerId);
        ClearItemHud(ev.Player); ClearBuffHud(ev.Player);
    }
}
