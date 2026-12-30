using Dalamud.Plugin.Ipc.Exceptions;

namespace TirelessShopper.Plugins;

/// <summary>Calls to other plugins, which can be missing, older or busy at any time.</summary>
internal static class Ipc
{
    private static readonly Dictionary<string, DateTime> Reported = [];

    private static HashSet<string> loaded = [];
    private static DateTime loadedAt;

    /// <summary>The window asks on every frame, so the answer is kept for a moment.</summary>
    public static bool IsLoaded(string internalName)
    {
        if (DateTime.UtcNow - loadedAt > TimeSpan.FromSeconds(1))
        {
            loaded = [.. Svc.PluginInterface.InstalledPlugins.Where(x => x.IsLoaded).Select(x => x.InternalName)];
            loadedAt = DateTime.UtcNow;
        }

        return loaded.Contains(internalName);
    }

    public static void PluginsChanged() => loadedAt = default;

    public static T Ask<T>(Func<T> call, T otherwise)
    {
        try
        {
            return call();
        }
        catch (IpcNotReadyError)
        {
            return otherwise;
        }
        catch (Exception e)
        {
            Report(e);
            return otherwise;
        }
    }

    public static bool Tell(Action call) => Ask(() =>
    {
        call();
        return true;
    }, false);

    private static void Report(Exception e)
    {
        // Once a minute is enough for something that is asked on every frame.
        if (Reported.TryGetValue(e.Message, out var last) && DateTime.UtcNow - last < TimeSpan.FromMinutes(1))
            return;
        Reported[e.Message] = DateTime.UtcNow;
        Svc.Log.Warning(e, "A call to another plugin failed");
    }
}
