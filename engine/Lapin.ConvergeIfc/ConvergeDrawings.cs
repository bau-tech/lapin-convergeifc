using System.Text.Json.Nodes;
using Lapin.Geometry;
using Lapin.Model;
using Lapin.Platform;

namespace Lapin.ConvergeIfc;

/// <summary>A plan or section view of the project that Send can carry along as a DXF; <see cref="Problem"/>: why it cannot be placed.</summary>
public sealed record DrawingView(string Id, string Name, string Kind, string? Storey, string? Problem);

/// <summary>Where a view's DXF lies in the model, as the server takes it (<see cref="ConvergeServer.PlacePlan"/>, <see cref="ConvergeServer.PlaceSection"/>).</summary>
public abstract record DrawingPlace;

/// <summary>A plan: turned by <paramref name="Rotation"/> (radians), at the height <paramref name="Elevation"/> (metres).</summary>
public sealed record PlanPlace(double Rotation, double Elevation) : DrawingPlace;

/// <summary>A section: its DXF's x runs from <paramref name="Origin"/> along <paramref name="Run"/>, its y up from <paramref name="Z0"/>.</summary>
public sealed record SectionPlace(double[] Origin, double[] Run, double[] Look, double? Depth, IReadOnlyList<double> Levels, double Z0) : DrawingPlace;

/// <summary>
/// The project's floor plans and sections as DXF for a Converge IFC server, each with its place in the model the IFC export makes
/// (the same coordinates: Lapin's internal origin, metres): a plan's DXF is in internal millimetres (turned as a turned plan shows),
/// a section's along its line and up, from its frame's origin.
/// </summary>
public static class ConvergeDrawings
{
    /// <summary>The plans and sections of the project, plans first, by name.</summary>
    public static List<DrawingView> List(IQueryContext q)
    {
        var storeys = q.Model.OfClass("IfcBuildingStorey").ToDictionary(s => s.Id, s => s.Name);
        return q.Model.OfClass(Views.Class)
            .Select(v => (View: v, Kind: v.Str("kind")))
            .Where(x => x.Kind is "plan" or "section")
            .Select(x => new DrawingView(x.View.Id, x.View.Name, x.Kind!, x.View.Str("storeyId") is { } sid && storeys.TryGetValue(sid, out var n) ? n : null,
                x.Kind == "section" ? SectionProblem(q, x.View) : null))
            .OrderBy(d => d.Kind == "plan" ? 0 : 1).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A view by id, a plan or a section; null for anything else.</summary>
    public static Entity? Find(IQueryContext q, string id) => Views.Find(q.Model, id) is { } v && v.Str("kind") is "plan" or "section" ? v : null;

    /// <summary>The view as DXF, in the coordinates <see cref="Place"/> says.</summary>
    public static byte[] Dxf(IQueryContext q, Entity view)
    {
        // Views.Dxf gained an optional parameter (profile) in newer Lapin releases; a call compiled against one signature
        // fails with MissingMethodException on the other. Looked up by reflection, so one package runs on both.
        var m = typeof(Views).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(x => x.Name == "Dxf" && x.ReturnType == typeof(byte[]))
            .Select(x => (Method: x, Params: x.GetParameters()))
            .Where(x => x.Params.Length >= 3 && x.Params[0].ParameterType == typeof(IQueryContext) && x.Params[1].ParameterType == typeof(Entity) && x.Params[2].ParameterType == typeof(string))
            .OrderBy(x => x.Params.Length)
            .FirstOrDefault();
        if (m.Method == null) throw new InvalidOperationException("This Lapin has no Views.Dxf this module can call.");
        var args = new object?[m.Params.Length];
        args[0] = q; args[1] = view; args[2] = "internal";
        for (var i = 3; i < args.Length; i++) args[i] = m.Params[i].HasDefaultValue ? m.Params[i].DefaultValue : null;
        try { return (byte[])m.Method.Invoke(null, args)!; }
        catch (System.Reflection.TargetInvocationException e) when (e.InnerException != null) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    }

    /// <summary>Where the view's DXF lies in the model; null (with the reason in <see cref="SectionProblem"/>) for a section that cannot be placed.</summary>
    public static DrawingPlace? Place(IQueryContext q, Entity view)
    {
        if (view.Str("kind") == "plan")
        {
            // The DXF of a turned plan is turned by Views.Turn about the internal origin: turned back by as much.
            var elevation = view.Str("storeyId") is { } sid && q.Model.Get(sid) is { } storey ? storey.Num("elevation") : 0;
            var turn = Views.Turn(q.Model, view);
            return new PlanPlace(turn == 0 ? 0 : -turn, elevation);
        }
        var r = Views.Render(q, view, withMarks: false);
        if (Problem(r) != null || r.Frame is not { } f) return null;
        var levels = q.Model.OfClass("IfcBuildingStorey").Select(s => s.Num("elevation")).Distinct().Order().ToList();
        return new SectionPlace([f.Origin.X, f.Origin.Y], [f.Right.X, f.Right.Y], [f.Dir.X, f.Dir.Y], r.Depth, levels, f.Origin.Z);
    }

    /// <summary>Why a section cannot be placed in the model: a stepped one (several frames), or one not upright; null when it can.</summary>
    public static string? SectionProblem(IQueryContext q, Entity view) => Problem(Views.Render(q, view, withMarks: false));

    static string? Problem(Views.Rendered r)
    {
        if (r.Frames is { Count: > 1 }) return "A stepped section is sent, but not placed in the model.";
        if (r.Frame is not { } f) return "This section has no place in the model.";
        // Upright: x across the plan, y straight up, looking across the plan (Converge cuts the model with an upright plane).
        const double tol = 1e-6;
        if (Math.Abs(f.Right.Z) > tol || Math.Abs(f.Up.X) > tol || Math.Abs(f.Up.Y) > tol || Math.Abs(f.Up.Z - 1) > tol || Math.Abs(f.Dir.Z) > tol)
            return "A section that is not upright is sent, but not placed in the model.";
        return null;
    }

    /// <summary>
    /// A drawing's file name on the server: the model's name, then the view's (<c>House_Ground-floor.dxf</c>), in letters, digits, dots,
    /// dashes and underscores, so the server's naming takes it and the next send finds it again.
    /// </summary>
    public static string FileName(string modelFileName, string viewName)
    {
        static string Clean(string s)
        {
            var chars = s.Trim().Select(c => char.IsLetterOrDigit(c) || c is '.' or '_' ? c : '-').ToArray();
            var t = new string(chars);
            while (t.Contains("--", StringComparison.Ordinal)) t = t.Replace("--", "-", StringComparison.Ordinal);
            return t.Trim('-', '.');
        }
        var stem = Clean(Path.GetFileNameWithoutExtension(modelFileName));
        var view = Clean(viewName);
        return $"{(stem.Length > 0 ? stem : "model")}_{(view.Length > 0 ? view : "drawing")}.dxf";
    }
}
