using System.Reflection;
using HarmonyLib;

namespace LinuxOriginal;

internal static class LinuxUpdateGuard
{
    public static void Install()
    {
        var assembly = typeof(HXN.App).Assembly;

        var updater = assembly.GetType(
            "HXN.Services.Containers.AppUpdateService",
            true
        )!;

        var network = assembly.GetType(
            "HXN.Services.Containers.NetworkCheckService",
            true
        )!;

        var harmony = new Harmony(
            "linux.ngenuity.update-guard"
        );

        void Block(Type type, string method, string prefix)
        {
            var original = AccessTools.Method(type, method)
                ?? throw new MissingMethodException(
                    type.FullName, method);

            var replacement = AccessTools.Method(
                typeof(LinuxUpdateGuard), prefix)
                ?? throw new MissingMethodException(prefix);

            harmony.Patch(
                original,
                prefix: new HarmonyMethod(replacement)
            );

            Console.WriteLine(
                "[ACTUALIZADOR BLOQUEADO] " + method
            );
        }

        Block(updater, "IsInstalled", nameof(NotInstalled));

        Block(updater, "StartService", nameof(BlockAsync));
        Block(updater, "CheckForUpdateAsync", nameof(BlockAsync));
        Block(updater, "DownloadUpdateAsync", nameof(BlockAsync));

        Block(
            updater,
            "ApplyAndRestartAsync",
            nameof(BlockRestart)
        );

        Block(
            updater,
            "GetReleaseNotesAsync",
            nameof(BlockReleaseNotes)
        );

        Block(network, "StartService", nameof(BlockAsync));
    }

    private static bool NotInstalled(ref bool __result)
    {
        __result = false;
        return false;
    }

    private static bool BlockAsync(ref Task<bool> __result)
    {
        __result = Task.FromResult(false);
        return false;
    }

    private static bool BlockRestart(ref Task __result)
    {
        __result = Task.CompletedTask;
        return false;
    }

    private static bool BlockReleaseNotes(
        ref Task<List<string>> __result)
    {
        __result = Task.FromResult(new List<string>());
        return false;
    }
}
