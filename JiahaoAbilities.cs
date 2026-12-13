using System;
using System.Linq;
using System.Reflection;
using LabApi.Features.Wrappers;
using LabApi.Loader;

namespace Qlz;

/// <summary>Optional Jiahao plugin lookup; without that plugin the drink keeps its own effects only.</summary>
internal static class JiahaoAbilities
{
    /// <summary>
    /// Lends a slightly weaker temporary set of the Jiahao role's ability keys and passive and starts its music
    /// skill and spin. Returns whether the abilities were granted; <paramref name="playing"/> reports whether
    /// Jiahao's music is now playing so the drink's own track can step aside.
    /// </summary>
    public static bool TryGrant(Player player, float seconds, out bool playing)
    {
        playing = false;
        if (!(seconds >= 1f)) return false;
        Type? plugin = PluginLoader.EnabledPlugins
            .FirstOrDefault(p => p.GetType().Assembly.GetName().Name == "Jiahao")?.GetType();
        MethodInfo? grant = plugin?.GetMethod("TryGrantTemporary", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(Player), typeof(float), typeof(bool), typeof(bool).MakeByRefType() }, null);
        if (grant?.ReturnType != typeof(bool)) return false;
        object[] args = { player, seconds, true, false };
        if (!(bool)grant.Invoke(null, args)) return false;
        playing = (bool)args[3];
        return true;
    }
}
