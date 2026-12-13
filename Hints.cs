using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LabApi.Features.Wrappers;
using UnityEngine;
using Logger = LabApi.Features.Console.Logger;

namespace Qlz;

internal static class Hints
{
    private const string Group = "qlz";
    private sealed class Entry
    {
        public object Display = null!;
        public object Hint = null!;
        public string Text = string.Empty;
        public float X;
        public float Y;
        public int FontSize;
        public string Alignment = string.Empty;
        public float ExpiresAt;
    }
    private static readonly Dictionary<(Player Player, string Id), Entry> Active = new();
    private static readonly List<(Player Player, string Id)> ExpiredScratch = new();
    private static Type? hintType;
    private static MethodInfo? getDisplay, add, remove;
    private static PropertyInfo? textProperty, xProperty, yProperty, fontSizeProperty, alignmentProperty;
    private static bool ready, failed, warned;

    // Zero lifetime is only for persistent HUD rows, removed explicitly by their owner.
    public static void Show(Player player, string id, string text, float y = 560f,
        int fontSize = 24, float lifetime = 6f, float x = 0f, string alignment = "Center")
    {
        if (player == null || player.ReferenceHub == null) return;
        if (!TryInitialize())
        {
            // Multiple native hints overwrite one another, so only use this for notices.
            if (lifetime > 0) player.SendHint(text, lifetime);
            return;
        }
        try
        {
            var key = (player, id);
            if (Active.TryGetValue(key, out Entry? entry))
            {
                if (!string.Equals(entry.Text, text, StringComparison.Ordinal))
                {
                    textProperty!.SetValue(entry.Hint, text);
                    entry.Text = text;
                }
                entry.ExpiresAt = lifetime > 0 ? Time.realtimeSinceStartup + lifetime : float.PositiveInfinity;
                if (!entry.X.Equals(x)) { xProperty!.SetValue(entry.Hint, x); entry.X = x; }
                if (!entry.Y.Equals(y)) { yProperty!.SetValue(entry.Hint, y); entry.Y = y; }
                if (entry.FontSize != fontSize) { fontSizeProperty!.SetValue(entry.Hint, fontSize); entry.FontSize = fontSize; }
                if (!string.Equals(entry.Alignment, alignment, StringComparison.Ordinal))
                {
                    alignmentProperty!.SetValue(entry.Hint, Enum.Parse(alignmentProperty.PropertyType, alignment));
                    entry.Alignment = alignment;
                }
                return;
            }
            object display = getDisplay!.Invoke(null, new object[] { player.ReferenceHub })!;
            object hint = Activator.CreateInstance(hintType!)!;
            Set(hint, "Id", "qlz." + id);
            textProperty!.SetValue(hint, text);
            xProperty!.SetValue(hint, x);
            yProperty!.SetValue(hint, y);
            fontSizeProperty!.SetValue(hint, fontSize);
            Set(hint, "LineHeight", 6f);
            alignmentProperty!.SetValue(hint, Enum.Parse(alignmentProperty.PropertyType, alignment));
            SetEnum(hint, "YCoordinateAlign", "Top");
            SetEnum(hint, "SyncSpeed", "Fast");
            add!.Invoke(display, new[] { hint, Group });
            Active[key] = new Entry
            {
                Display = display, Hint = hint, Text = text,
                X = x, Y = y, FontSize = fontSize, Alignment = alignment,
                ExpiresAt = lifetime > 0 ? Time.realtimeSinceStartup + lifetime : float.PositiveInfinity,
            };
        }
        catch (Exception ex)
        {
            Warn("HSM 显示失败：" + ex.GetBaseException().Message);
            if (lifetime > 0) player.SendHint(text, lifetime);
        }
    }

    public static void Tick(float now)
    {
        if (Active.Count == 0) return;
        ExpiredScratch.Clear();
        foreach (var pair in Active)
            if (pair.Value.ExpiresAt <= now) ExpiredScratch.Add(pair.Key);
        if (ExpiredScratch.Count == 0) return;
        for (int i = 0; i < ExpiredScratch.Count; i++)
            Remove(ExpiredScratch[i].Player, ExpiredScratch[i].Id);
        ExpiredScratch.Clear();
    }
    public static void Remove(Player player, string id)
    {
        var key = (player, id);
        if (!Active.TryGetValue(key, out Entry? entry)) return;
        RemoveEntry(entry);
        Active.Remove(key);
    }
    public static void Clear(Player player)
    {
        foreach (var key in Active.Keys.Where(k => k.Player == player).ToArray()) Remove(player, key.Id);
    }
    public static void ClearAll()
    {
        foreach (Entry entry in Active.Values) RemoveEntry(entry);
        Active.Clear();
    }
    public static void Reset()
    {
        ClearAll();
        ready = failed = warned = false;
    }
    private static void RemoveEntry(Entry entry)
    {
        try { remove!.Invoke(entry.Display, new[] { entry.Hint, Group }); }
        catch (Exception ex) { Warn("HSM 移除失败：" + ex.GetBaseException().Message); }
    }
    private static void Set(object hint, string name, object value) => hintType!.GetProperty(name)!.SetValue(hint, value);
    private static void SetEnum(object hint, string name, string value)
    {
        PropertyInfo property = hintType!.GetProperty(name)!;
        property.SetValue(hint, Enum.Parse(property.PropertyType, value));
    }
    private static bool TryInitialize()
    {
        if (ready) return true;
        if (failed) return false;
        Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a =>
            a.GetName().Name?.StartsWith("HintServiceMeow", StringComparison.OrdinalIgnoreCase) == true);
        // Retry later if HSM loads after QLZ.
        if (assembly == null) { Warn("未加载 HSM，暂时仅显示原生短提示。"); return false; }
        try
        {
            Type display = assembly.GetType("HintServiceMeow.Core.Utilities.PlayerDisplay", true)!;
            Type abstractHint = assembly.GetType("HintServiceMeow.Core.Models.Hints.AbstractHint", true)!;
            hintType = assembly.GetType("HintServiceMeow.Core.Models.Hints.Hint", true)!;
            getDisplay = display.GetMethod("Get", new[] { typeof(ReferenceHub) });
            add = display.GetMethod("AddHint", new[] { abstractHint, typeof(string) });
            remove = display.GetMethod("RemoveHint", new[] { abstractHint, typeof(string) });
            textProperty = abstractHint.GetProperty("Text");
            xProperty = hintType.GetProperty("XCoordinate");
            yProperty = hintType.GetProperty("YCoordinate");
            fontSizeProperty = hintType.GetProperty("FontSize");
            alignmentProperty = hintType.GetProperty("Alignment");
            ready = getDisplay != null && add != null && remove != null && textProperty != null
                && xProperty != null && yProperty != null && fontSizeProperty != null && alignmentProperty != null;
            failed = !ready;
            if (failed) Warn("HSM 版本不兼容，暂时仅显示原生短提示。");
            return ready;
        }
        catch (Exception ex) { failed = true; Warn("HSM 初始化失败：" + ex.GetBaseException().Message); return false; }
    }
    private static void Warn(string message)
    {
        if (warned) return;
        warned = true;
        Logger.Warn("[QLZ] " + message);
    }
}
