using System;
using System.Linq;
using System.Reflection;
using LabApi.Features.Wrappers;
using LabApi.Loader;

namespace Qlz;

/// <summary>Optional Jiahao plugin lookup; without that plugin the drink keeps its own effects only.</summary>
internal static class JiahaoAbilities
{
    /// <summary>Lends the Jiahao role's ability keys and passive, starting its music skill and spin.</summary>
    public static bool TryGrant(Player player, float seconds)
    {
        if (!(seconds >= 1f)) return false;
        Type? plugin = PluginLoader.EnabledPlugins
            .FirstOrDefault(p => p.GetType().Assembly.GetName().Name == "Jiahao")?.GetType();
        MethodInfo? grant = plugin?.GetMethod("TryGrantTemporary", BindingFlags.Public | BindingFlags.Static, null,
            new[] { typeof(Player), typeof(float), typeof(bool) }, null);
        if (grant?.ReturnType != typeof(bool)) return false;
        return (bool)grant.Invoke(null, new object[] { player, seconds, true });
    }
}
