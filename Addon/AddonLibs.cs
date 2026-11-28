using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Vellichor.Addon;

/// Where each framework's own Lua libraries are. They are not ours to ship, so the local folder beside the
/// addons (addons/libs for Windower, plugins/libs for Ashita) wins when the user has put them there, and
/// otherwise they are read from the user's own Windower or Ashita install, found the way InstallLocator
/// finds the game.
public static class AddonLibs
{
    public static string Resolve(string addonsFolder, string kind)
    {
        string local = Path.Combine(addonsFolder, AddonLoader.LibsFolder);
        if (HasLua(local)) return local;
        string[] installs = kind == "ashita"
            ? new[] { "Ashita", "Ashita4", "Ashita v4", "Program Files (x86)/Ashita", "Program Files/Ashita" }
            : new[] { "Windower4", "Windower", "Program Files (x86)/Windower4", "Program Files/Windower4" };
        foreach (var dir in Dat.InstallLocator.OnWindowsDrive(installs).Concat(InstallsByLauncher(kind)))
        {
            string libs = Path.Combine(dir, "addons", "libs");
            if (HasLua(libs)) return libs;
        }
        return local;
    }

    /// Windower's generated resource tables (res/<name>.lua). In a Windower install res sits beside addons, so
    /// a res folder beside our addons folder wins, then the user's Windower install's.
    public static string ResolveRes(string addonsFolder)
    {
        string local = Path.GetFullPath(Path.Combine(addonsFolder, "..", "res"));
        if (HasLua(local)) return local;
        string[] installs = { "Windower4", "Windower", "Program Files (x86)/Windower4", "Program Files/Windower4" };
        foreach (var dir in Dat.InstallLocator.OnWindowsDrive(installs).Concat(InstallsByLauncher("windower")))
        {
            string res = Path.Combine(dir, "res");
            if (HasLua(res)) return res;
        }
        return local;
    }

    /// Users name the install folder whatever they like ("Xi Windower"), so also take any folder one level
    /// under a drive root or Program Files that holds the framework's launcher.
    private static IEnumerable<string> InstallsByLauncher(string kind)
    {
        string[] launchers = kind == "ashita" ? new[] { "Ashita-cli.exe", "Ashita.exe" } : new[] { "Windower.exe" };
        foreach (var parent in Dat.InstallLocator.OnWindowsDrive("", "Program Files (x86)", "Program Files"))
        {
            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(parent).ToList(); } catch { continue; }
            foreach (var dir in dirs)
                if (launchers.Any(l => File.Exists(Path.Combine(dir, l)))) yield return dir;
        }
    }

    private static bool HasLua(string dir)
    {
        try { return Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.lua").Any(); }
        catch { return false; }
    }
}
