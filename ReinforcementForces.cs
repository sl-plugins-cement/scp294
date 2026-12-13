using System;
using System.Reflection;
using InventorySystem.Items;
using System.Linq;
using LabApi.Loader;
using LabApi.Features.Wrappers;

namespace Qlz;

/// <summary>Optional ReinforcementsSystem lookup; without that plugin nobody belongs to a force.</summary>
internal sealed class ReinforcementForces
{
    private Func<Player, string?>? getForceId;
    private Func<Player, bool>? grantSunshine;
    private Func<bool>? daybreakActive;
    private Func<Player, ushort, bool>? isLacunaEscapeRevolver;
    private Type? resolvedType;
    private bool needsResolve = true;

    public void Enable()
    {
        AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
        needsResolve = true;
    }

    public void Disable()
    {
        AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
        getForceId = null; grantSunshine = null; daybreakActive = null; resolvedType = null;
        isLacunaEscapeRevolver = null;
        needsResolve = true;
    }

    public bool TryGrantSunshine(Player player) { Resolve(); return grantSunshine?.Invoke(player) == true; }
    public bool IsDaybreakActive() { Resolve(); return daybreakActive?.Invoke() == true; }
    public bool IsLacunaEscapeRevolver(Player player, FirearmItem firearm)
    {
        if (firearm.Type != ItemType.GunRevolver) return false;
        // The drink checks held weapons repeatedly. Once bound, the delegate reads the live plugin instance.
        if (needsResolve || isLacunaEscapeRevolver == null) Resolve();
        return isLacunaEscapeRevolver?.Invoke(player, firearm.Serial) == true;
    }

    public string? GetForceId(Player player)
    {
        Resolve();
        return getForceId?.Invoke(player);
    }

    private void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args) => needsResolve = true;

    private void Resolve()
    {
        Type? current = PluginLoader.EnabledPlugins.FirstOrDefault(p => p.GetType().Assembly.GetName().Name == "ReinforcementsSystem")?.GetType();
        if (!needsResolve && current == resolvedType) return;
        needsResolve = false;
        resolvedType = current;
        getForceId = null; grantSunshine = null; daybreakActive = null;
        isLacunaEscapeRevolver = null;
        if (current == null) return;
        MethodInfo? force = current.GetMethod("GetReinforcementForceId", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Player) }, null);
        if (force?.ReturnType == typeof(string)) getForceId = (Func<Player, string?>)Delegate.CreateDelegate(typeof(Func<Player, string?>), force);
        MethodInfo? grant = current.GetMethod("TryGrantSunshine", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Player) }, null);
        if (grant?.ReturnType == typeof(bool)) grantSunshine = (Func<Player, bool>)Delegate.CreateDelegate(typeof(Func<Player, bool>), grant);
        MethodInfo? active = current.GetMethod("IsDaybreakActive", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
        if (active?.ReturnType == typeof(bool)) daybreakActive = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), active);
        MethodInfo? revolver = current.GetMethod("IsLacunaEscapeRevolver", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(Player), typeof(ushort) }, null);
        if (revolver?.ReturnType == typeof(bool)) isLacunaEscapeRevolver = (Func<Player, ushort, bool>)Delegate.CreateDelegate(typeof(Func<Player, ushort, bool>), revolver);
    }
}
