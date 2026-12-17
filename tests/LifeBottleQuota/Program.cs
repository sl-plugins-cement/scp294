using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Qlz;

internal static class Program
{
    private static int checks;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++;
    }

    public static void Main()
    {
        var quota = new LifeBottleQuota();
        Check(quota.CanReceive(1, 100), "新生命可领取");
        Check(quota.CanReceive(1, 100), "仅检查资格/取消交互不消耗额度");
        quota.RecordReceived(1, 100);
        Check(!quota.CanReceive(1, 100), "成功出货后拒绝同生命领取");
        Check(quota.CanReceive(2, 200), "其他玩家独立额度");
        Check(quota.CanReceive(1, 101), "复活后新生命可领取");
        quota.RecordReceived(1, 101);
        Check(!quota.CanReceive(1, 101), "新生命领取后再次锁定");
        quota.RecordReceived(2, 200);
        quota.Forget(1);
        Check(quota.CanReceive(1, 101) && !quota.CanReceive(2, 200), "离开清理仅影响自己");
        quota.Reset();
        Check(quota.CanReceive(1, 101) && quota.CanReceive(2, 200), "回合重置清理所有额度");

        // config.yml is the blank operational template: its keys are exactly OperationalConfig's, nested vectors included.
        static string Snake(string name) =>
            Regex.Replace(Regex.Replace(name, "([A-Z])([A-Z][a-z])", "$1_$2"), "([a-z0-9])([A-Z])", "$1_$2").ToLowerInvariant();
        var yaml = new List<string>();
        string parent = "";
        foreach (string raw in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "config.yml")))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            int separator = line.IndexOf(':');
            string key = line.Substring(0, separator);
            Check(line.Substring(separator + 1).Trim().Length == 0, "Template value is blank: " + key);
            yaml.Add(char.IsWhiteSpace(raw[0]) ? parent + "." + key : key);
            if (!char.IsWhiteSpace(raw[0])) parent = key;
        }
        var schema = new List<string>();
        foreach (PropertyInfo property in typeof(OperationalConfig).GetProperties().Where(p => p.CanWrite))
        {
            string key = Snake(property.Name);
            schema.Add(key);
            if (property.PropertyType == typeof(VectorOverride))
                foreach (string axis in new[] { "x", "y", "z" }) schema.Add(key + "." + axis);
        }
        Check(yaml.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(schema.OrderBy(k => k, StringComparer.Ordinal)),
            "config.yml lists exactly the OperationalConfig keys");
        Check(yaml.Count(k => !k.Contains('.')) == 16, "16 operational keys");
        var defaults = new OperationalConfig().Resolve();
        var shipped = new Config();
        Check(defaults.MachineScale == shipped.MachineScale && defaults.SpawnDelay == shipped.SpawnDelay &&
            defaults.BlockedReinforcementForces.ContainsKey("tau9"), "Blank overrides keep the build defaults");
        var overridden = new OperationalConfig { MachineScale = 5, SpawnOnRoundStart = false, MachinePosition = new VectorOverride { Y = 7 } }.Resolve();
        Check(overridden.MachineScale == 5 && !overridden.SpawnOnRoundStart && overridden.MachinePosition.y == 7 &&
            overridden.MachinePosition.x == shipped.MachinePosition.x, "Explicit values, including false, override one component at a time");
        Check(new OperationalConfig { BlockedReinforcementForces = new() }.Resolve().BlockedReinforcementForces.Count == 0,
            "An explicit empty force map bars nobody");
        Check(OperationalConfig.ResolveOrDefault(null).IsEnabled, "An empty YAML document resolves to defaults");

        // A short gameplay walkthrough cannot establish the legendary roll's probability.
        Check(DrinkRolls.TryCreate(new DrinkOdds(), out DrinkRolls? rolls, out _), "Default odds form a valid lottery");
        var counts = new Dictionary<Drink, int>();
        for (int ticket = 0; ticket < DrinkRolls.Tickets; ticket++)
        {
            Drink drink = rolls!.Pick(ticket);
            counts.TryGetValue(drink, out int count);
            counts[drink] = count + 1;
        }
        Check(counts.Count == 8 && DrinkRolls.Tickets == 10000, "Exact 10,000-ticket lottery");
        Check(!counts.ContainsKey(Drink.Sunshine), "Sunshine disabled at 0%");
        foreach (Drink drink in new[] { Drink.Scp207, Drink.Ahead, Drink.QiaoLeZi, Drink.SixtySeven, Drink.Vodka,
            Drink.CompoundV, Drink.Meteor, Drink.Jiahao })
            Check(counts[drink] == 1250, $"{drink} 12.5%");
        foreach (int invalid in new[] { -1, DrinkRolls.Tickets })
        {
            bool rejected = false;
            try { rolls!.Pick(invalid); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, "Lottery rejects an out-of-range ticket");
        }
        DrinkOdds Only207() => new()
        {
            Scp207ChancePercent = 100, AheadChancePercent = 0, QiaoLeZiChancePercent = 0,
            SixtySevenChancePercent = 0, VodkaChancePercent = 0, CompoundVChancePercent = 0,
            MeteorChancePercent = 0, JiahaoChancePercent = 0, SunshineChancePercent = 0,
        };
        var nativeOnly = Only207();
        Check(DrinkRolls.TryCreate(nativeOnly, out DrinkRolls? forced, out _), "100% native bottle config accepted");
        bool allNative = true;
        for (int i = 0; i < DrinkRolls.Tickets; i++) allNative &= forced!.Pick(i) == Drink.Scp207;
        Check(allNative, "Zero-weight rare drinks cannot be selected");
        nativeOnly.Scp207ChancePercent = 0;
        Check(forced!.Pick(DrinkRolls.Tickets - 1) == Drink.Scp207, "Loaded odds are an immutable snapshot");
        var tiny = Only207();
        tiny.Scp207ChancePercent = 99.99;
        tiny.JiahaoChancePercent = 0.01;
        Check(DrinkRolls.TryCreate(tiny, out DrinkRolls? minimum, out _) &&
            minimum!.Pick(9998) == Drink.Scp207 && minimum.Pick(9999) == Drink.Jiahao, "Smallest supported percentage and ticket boundary");
        foreach (double invalid in new[] { -1, 101, 99, 0, double.NaN, double.PositiveInfinity, double.NegativeInfinity, 99.999 })
        {
            var bad = Only207();
            bad.Scp207ChancePercent = invalid;
            Check(!DrinkRolls.TryCreate(bad, out DrinkRolls? rejected, out string error) && rejected == null && error.Length > 0,
                "Invalid odds rejected with a diagnostic: " + invalid);
        }
        var over = new DrinkOdds { Scp207ChancePercent = 79 };
        Check(!DrinkRolls.TryCreate(over, out _, out _), "Combined total over 100% rejected");
        Console.WriteLine($"Passed {checks} life quota/operational configuration/rarity checks.");
    }
}

namespace UnityEngine
{
    public struct Vector3
    {
        public float x, y, z;
        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public static Vector3 zero => new(0, 0, 0);
    }
}
