using InventorySystem.Items;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using CommandSystem;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Features.Wrappers;
using LabApi.Loader.Features.Plugins;
using PlayerRoles;
using UnityEngine;

namespace Scp294ModelFixture;

// Candidate-only arrangement and read-only inspection; native client input dispenses drinks.
public sealed class FixturePlugin : Plugin
{
    public override string Name => "SCP294ModelFixture";
    public override string Description => "Offline SCP-294 model fixture.";
    public override string Author => "Codex";
    public override Version Version => new(1, 0, 0);
    public override Version RequiredApiVersion => new(LabApiProperties.CompiledVersion);
    internal static readonly Dictionary<int, (int Attempts, int Cancelled)> Native207Damage = new();
    public override void Enable() => PlayerEvents.Hurting += Observe207Damage;
    public override void Disable()
    {
        PlayerEvents.Hurting -= Observe207Damage;
        Native207Damage.Clear();
    }

    private static void Observe207Damage(PlayerHurtingEventArgs ev)
    {
        if (Environment.GetEnvironmentVariable("OFFLINE_LAB_OBSERVER") != "1" ||
            ev.DamageHandler is not PlayerStatsSystem.UniversalDamageHandler damage ||
            damage.TranslationId != PlayerStatsSystem.DeathTranslations.Scp207.Id) return;
        Native207Damage.TryGetValue(ev.Player.PlayerId, out var previous);
        Native207Damage[ev.Player.PlayerId] = (previous.Attempts + 1, previous.Cancelled + (ev.IsAllowed ? 0 : 1));
    }
}

[CommandHandler(typeof(RemoteAdminCommandHandler))]
public sealed class FixtureCommand : ICommand
{
    private static AdminToys.AdminToyBase[] observedToys = Array.Empty<AdminToys.AdminToyBase>();
    public string Command => "scp294fixture";
    public string[] Aliases => Array.Empty<string>();
    public string Description => "Offline-only model arrangement and inspection.";
    private static Vector3 Approach(PrimitiveObjectToy root) => root.Transform.TransformPoint(new Vector3(0, 1.04f, -1.65f));
    // Read-only probe of the public ReinforcementsSystem API the SCP-294 candidate consumes.
    private static string ReinforcementForce(Player player)
    {
        foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.GetName().Name != "ReinforcementsSystem") continue;
            var method = assembly.GetType("ReinforcementsSystem.ReinforcementsSystemPlugin")?.GetMethod("GetReinforcementForceId", new[] { typeof(Player) });
            return method == null ? "<missing-api>" : (string)method.Invoke(null, new object[] { player }) ?? "";
        }
        return "<rs-not-loaded>";
    }

    public bool Execute(ArraySegment<string> args, ICommandSender sender, out string response)
    {
        if (Environment.GetEnvironmentVariable("OFFLINE_LAB_OBSERVER") != "1" ||
            !sender.CheckPermission(PlayerPermissions.ServerConfigs, out _))
        {
            response = "Offline observer and ServerConfigs permission required.";
            return false;
        }
        var roots = PrimitiveObjectToy.List.Where(t => !t.IsDestroyed && t.GameObject.name == "SCP294-CoffeeMachine").ToArray();
        if (args.Count == 2 && args.At(0) == "audio-volume" &&
            float.TryParse(args.At(1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float volume) &&
            (volume == 0.6f || volume == 1f))
        {
            var speaker = SpeakerToy.List.Single(s => !s.IsDestroyed && s.GameObject.name == "SCP294-CabinetSpeaker");
            speaker.Volume = volume;
            response = "FIXTURE_OK audio-volume";
            return true;
        }
        if (args.Count == 1 && args.At(0) == "native-odds")
        {
            // Drink odds are tuned in code; scenarios that need a deterministic bottle replace the loaded lottery.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var plugin = LabApi.Loader.PluginLoader.EnabledPlugins.Single(p => p.GetType().FullName == "Qlz.QlzPlugin");
            Assembly assembly = plugin.GetType().Assembly;
            object odds = Activator.CreateInstance(assembly.GetType("Qlz.DrinkOdds", true), true);
            foreach (PropertyInfo property in odds.GetType().GetProperties())
                property.SetValue(odds, property.Name == "Scp207ChancePercent" ? 100d : 0d);
            var create = assembly.GetType("Qlz.DrinkRolls", true).GetMethod("TryCreate", BindingFlags.Static | BindingFlags.NonPublic);
            object[] parameters = { odds, null, null };
            if (!(bool)create.Invoke(null, parameters)) { response = "Native odds rejected: " + parameters[2]; return false; }
            plugin.GetType().GetField("lottery", flags).SetValue(plugin, parameters[1]);
            response = "FIXTURE_OK native-odds";
            return true;
        }
        if (args.Count == 1 && args.At(0) == "audio")
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var plugin = LabApi.Loader.PluginLoader.EnabledPlugins.Single(p => p.GetType().FullName == "Qlz.QlzPlugin");
            object audio = plugin.GetType().GetField("cabinetAudio", flags).GetValue(plugin);
            long Read(string name) => audio == null ? 0 : Convert.ToInt64(audio.GetType().GetProperty(name, flags).GetValue(audio));
            var eligible = Player.List.Where(p => audio != null && (bool)audio.GetType().GetMethod("CanHear", flags).Invoke(audio, new object[] { p })).Select(p => p.PlayerId);
            int speakers = SpeakerToy.List.Count(s => !s.IsDestroyed && s.GameObject.name == "SCP294-CabinetSpeaker");
            var speaker = SpeakerToy.List.FirstOrDefault(s => !s.IsDestroyed && s.GameObject.name == "SCP294-CabinetSpeaker");
            Vector3 local = speaker != null && roots.Length == 1 ? roots[0].Transform.InverseTransformPoint(speaker.Position) : Vector3.zero;
            response = FormattableString.Invariant($"AUDIO_STATE {{\"active\":{(audio != null ? "true" : "false")},\"speakers\":{speakers},\"packets\":{Read("PacketsSent")},\"bytes\":{Read("PayloadBytesSent")},\"listeners\":{Read("ListenerCount")},\"eligible\":[{string.Join(",", eligible)}],\"localX\":{local.x},\"localY\":{local.y},\"localZ\":{local.z},\"volume\":{speaker?.Volume ?? 0},\"minDistance\":{speaker?.MinDistance ?? 0}}}");
            return true;
        }
        if (args.Count == 0 || args.At(0) == "state")
        {
            if (roots.Length != 1)
            {
                response = "MODEL_STATE {\"roots\":" + roots.Length + ",\"survivingToys\":" + observedToys.Count(t => t != null) + "}";
                return true;
            }
            var root = roots[0];
            observedToys = root.GameObject.GetComponentsInChildren<AdminToys.AdminToyBase>();
            var target = root.GameObject.GetComponentInChildren<AdminToys.InvisibleInteractableToy>();
            Vector3 point = target.transform.position;
            Vector3 basePos = root.Transform.position;
            Vector3 approach = Approach(root);
            response = FormattableString.Invariant($"MODEL_STATE {{\"roots\":1,\"toys\":{observedToys.Length},\"x\":{point.x},\"y\":{point.y},\"z\":{point.z},\"baseX\":{basePos.x},\"baseY\":{basePos.y},\"baseZ\":{basePos.z},\"yaw\":{root.Transform.eulerAngles.y},\"approachX\":{approach.x},\"approachY\":{approach.y},\"approachZ\":{approach.z}}}");
            return true;
        }
        if (args.Count != 2 || !int.TryParse(args.At(1), out int id) || !Player.TryGet(id, out Player player))
        { response = "Usage: scp294fixture place|near|force|view|angle|fill|empty|injure|vulnerable|effects <id>"; return false; }
        switch (args.At(0))
        {
            case "audio-far":
                // Native Class-D spawn, far below the Surface cabinet.
                player.SetRole(RoleTypeId.ClassD);
                player.IsGodModeEnabled = true;
                break;
            case "effects":
                FixturePlugin.Native207Damage.TryGetValue(player.PlayerId, out var nativeDamage);
                response = FormattableString.Invariant($"EFFECT_STATE {{\"maxHealth\":{player.MaxHealth},\"health\":{player.Health},\"movement\":{player.GetEffect<CustomPlayerEffects.MovementBoost>().Intensity},\"slowness\":{player.GetEffect<CustomPlayerEffects.Slowness>().Intensity},\"scp207\":{player.GetEffect<CustomPlayerEffects.Scp207>().Intensity},\"scp207Duration\":{player.GetEffect<CustomPlayerEffects.Scp207>().Duration},\"damageReduction\":{player.GetEffect<CustomPlayerEffects.DamageReduction>().Intensity},\"cardiac\":{player.GetEffect<CustomPlayerEffects.CardiacArrest>().Intensity},\"stamina\":{player.ReferenceHub.playerStats.GetModule<PlayerStatsSystem.StaminaStat>().CurValue},\"scp207DamageAttempts\":{nativeDamage.Attempts},\"scp207DamageCancelled\":{nativeDamage.Cancelled}}}");
                return true;
            case "view":
                if (roots.Length != 1) { response = "Expected one machine."; return false; }
                player.Position = roots[0].Transform.TransformPoint(new Vector3(0, 1.04f, -3.35f));
                break;
            case "angle":
                if (roots.Length != 1) { response = "Expected one machine."; return false; }
                player.Position = roots[0].Transform.TransformPoint(new Vector3(-1.8f, 1.04f, -2.7f));
                break;
            case "place":
                if (roots.Length != 1) { response = "Expected one machine."; return false; }
                player.SetRole(RoleTypeId.Tutorial);
                player.IsGodModeEnabled = true;
                player.ClearInventory();
                player.Position = Approach(roots[0]);
                break;
            case "near":
                if (roots.Length != 1) { response = "Expected one machine."; return false; }
                player.Position = Approach(roots[0]);
                break;
            case "force":
                response = "FORCE_STATE {\"force\":\"" + ReinforcementForce(player) + "\",\"role\":\"" + player.Role + "\",\"alive\":" + (player.IsAlive ? "true" : "false") + "}";
                return true;
            case "fill":
                player.ClearInventory();
                for (int i = 0; i < 8; i++) player.AddItem(ItemType.Flashlight);
                break;
            case "empty": player.ClearInventory(); break;
            case "injure": player.Health = 50; break;
            case "vulnerable": player.IsGodModeEnabled = false; break;
            default: response = "Unknown fixture operation."; return false;
        }
        response = "FIXTURE_OK " + args.At(0);
        return true;
    }
}
