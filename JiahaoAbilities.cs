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
    /// Lends the Jiahao role's ability keys and passive and starts its music skill and spin.
    /// Returns whether Jiahao's music is now playing, so the drink's own track can step aside.
    /// </summary>
    public static bool TryGrantPlaying(Player player, float seconds)
    {
        if (!(seconds >= 1f)) return false;
        Type? plugin = PluginLoader.EnabledPlugins
            .FirstOrDefault(p => p.GetType().Assembly.GetName().Name == "Jiahao")?.GetType();
        MethodInfo? grant = plugin?.GetMethod("TryGrantTemporary", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(Player), typeof(float), typeof(bool), typeof(bool).MakeByRefType() }, null);
        if (grant?.ReturnType != typeof(bool)) return false;
        object[] args = { player, seconds, true, false };
        return (bool)grant.Invoke(null, args) && (bool)args[3];
    }
}
