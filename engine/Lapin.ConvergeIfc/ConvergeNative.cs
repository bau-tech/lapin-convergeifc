using Lapin.Platform;

namespace Lapin.ConvergeIfc;

/// <summary>
/// The project's own file (.lapin) kept next to the IFC it was sent with, so getting the model back can open the original
/// instead of importing the IFC (nothing lost). The two are told apart by name only: <c>Model.ifc</c> has <c>Model.lapin</c>.
/// Which version of the .lapin goes with which version of the IFC is told by the server's own upload times, nothing is
/// stored in either file: Send uploads the IFC first and the .lapin right after.
/// </summary>
public static class ConvergeNative
{
    /// <summary>The name of the Lapin file kept with an IFC file: its name without .ifc or .ifczip, with .lapin.</summary>
    public static string FileName(string ifcFileName)
    {
        var name = Path.GetFileName((ifcFileName ?? "").Replace('\\', '/'));
        foreach (var ext in new[] { ".ifczip", ".ifc" })
            if (name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { name = name[..^ext.Length]; break; }
        return (name.Length == 0 ? "model" : name) + ".lapin";
    }

    /// <summary>
    /// A file this connector kept (<see cref="ConvergeServer.KeptRoot"/>, in a folder of its own per server file) as a full path; anything
    /// else is refused, so the queries that open or show a file can be pointed at nothing of the user's.
    /// </summary>
    public static string Kept(string? path, bool lapinOnly)
    {
        var full = string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ConvergeServer.KeptRoot));
        var dir = full.Length == 0 ? null : Path.GetDirectoryName(full);
        if (dir == null || !string.Equals(Path.GetDirectoryName(dir), root, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(full) || (lapinOnly && !full.EndsWith(".lapin", StringComparison.OrdinalIgnoreCase)))
            throw new CommandException("That is not a file this connector kept.");
        return full;
    }

    /// <summary>This Lapin's own program, next to the engine's (the one that opens a project given on its command line); null when it is not there.</summary>
    public static string? LapinProgram()
    {
        var dir = Path.GetDirectoryName(Environment.ProcessPath);
        if (dir == null) return null;
        var exe = Path.Combine(dir, OperatingSystem.IsWindows() ? "lapin-desktop.exe" : "lapin-desktop");
        return File.Exists(exe) ? exe : null;
    }

    /// <summary>
    /// The version of the Lapin file that goes with version <paramref name="ifcVersionNo"/> of the IFC: the newest one uploaded at or
    /// after that IFC version and before the next IFC version (any later IFC, from Lapin or from another program, ends it). Null
    /// when there is none: the IFC then has no original, and is imported.
    /// </summary>
    public static ConvergeVersion? Match(IReadOnlyList<ConvergeVersion> ifc, IReadOnlyList<ConvergeVersion> native, int ifcVersionNo)
    {
        var mine = ifc.FirstOrDefault(v => v.VersionNo == ifcVersionNo);
        if (mine?.UploadedAt is not { } from) return null;
        var until = ifc.Where(v => v.VersionNo > ifcVersionNo && v.UploadedAt != null).OrderBy(v => v.VersionNo).Select(v => v.UploadedAt).FirstOrDefault();
        return native
            .Where(v => v.UploadedAt is { } t && t >= from && (until == null || t < until))
            .OrderByDescending(v => v.VersionNo).FirstOrDefault();
    }
}
