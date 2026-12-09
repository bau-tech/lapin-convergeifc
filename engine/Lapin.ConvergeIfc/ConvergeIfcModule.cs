using System.Diagnostics;
using System.Text.Json.Nodes;
using Lapin.Platform;
using Lapin.Platform.Cde.Remarks;

namespace Lapin.ConvergeIfc;

/// <summary>
/// The Converge IFC connector (docs/user.md): the project sent as IFC to a Converge IFC server (an ISO 19650 common data
/// environment, ifc-hub) as a new file or a new version of one, and a file's version fetched from it for the IFC import. The IFC itself is
/// made and read by the engine's own export and import (<c>project.exportIfc</c>, <c>project.importIfc</c>, by a path), so this module
/// only carries files: every call is a query, changing nothing of the project. None is a guest's to make (IModuleRegistry.HostOnly:
/// the account is the host's). Desktop only (module.json).
/// </summary>
public sealed class ConvergeIfcModule : ILapinModule
{
    public const string ModuleId = "convergeifc";
    public string Id => ModuleId;
    public string Name => "Converge IFC";

    /// <summary>The account of this engine, in memory only (<see cref="ConvergeServer"/>).</summary>
    readonly ConvergeServer _server;

    public ConvergeIfcModule() : this(null) { }

    /// <summary>With the handler the requests go through (the tests' way in, with no network).</summary>
    internal ConvergeIfcModule(HttpMessageHandler? handler) => _server = new ConvergeServer(handler);

    public void Register(IModuleRegistry r)
    {
        // The account is the host's, and send and fetch read and write files of the host's computer: no guest of a shared
        // session calls any of these.
        r.HostOnly(ModuleId + ".");

        // Who is signed in, on which server: the accounts of this session (one at most), never their tokens.
        r.Query("convergeifc.accounts", (_, _) => new JsonArray(_server.SignedIn is { } a ? [AccountJson(a)] : []));

        // Signs in with a personal API token (the server's account menu → API tokens), checked against the server; held in memory for
        // this session, the interface keeping it in the system's secure store.
        r.Query("convergeifc.setAccount", (q, a) => AccountJson(_server.SignIn((string?)a["server"], (string?)a["token"], q.Cancellation)));

        r.Query("convergeifc.forgetAccount", (_, _) =>
        {
            _server.SignOut();
            return new JsonObject { ["signedOut"] = true };
        });

        // The projects the account belongs to; canUpload says whether its roles there let it send.
        r.Query("convergeifc.projects", (q, _) =>
            new JsonArray(_server.Projects(q.Cancellation).Select(p => (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["code"] = p.Code, ["name"] = p.Name, ["canUpload"] = p.CanUpload,
                ["roles"] = new JsonArray(p.Roles.Select(x => (JsonNode)x).ToArray()),
            }).ToArray()));

        // The workspaces of the account; canCreate: it may make a project there (convergeifc.createProject).
        r.Query("convergeifc.workspaces", (q, _) =>
            new JsonArray(_server.Workspaces(q.Cancellation).Select(w => (JsonNode)new JsonObject
            {
                ["id"] = w.Id, ["name"] = w.Name, ["isDefault"] = w.IsDefault, ["canCreate"] = w.CanCreate,
            }).ToArray()));

        // A new project on the server (code: 2 to 8 letters or digits), the account its information manager and an author.
        r.Query("convergeifc.createProject", (q, a) =>
        {
            var p = _server.CreateProject((string?)a["code"], (string?)a["name"], (string?)a["workspaceId"], q.Cancellation);
            return new JsonObject
            {
                ["id"] = p.Id, ["code"] = p.Code, ["name"] = p.Name, ["canUpload"] = p.CanUpload,
                ["roles"] = new JsonArray(p.Roles.Select(x => (JsonNode)x).ToArray()),
            };
        });

        // A project's IFC files with their current version: what the pickers offer, to add a version to or to fetch from.
        r.Query("convergeifc.files", (q, a) =>
            new JsonArray(_server.Files(Required(a, "projectId"), q.Cancellation).Select(f => (JsonNode)new JsonObject
            {
                ["id"] = f.Id, ["fileName"] = f.FileName, ["versionNo"] = f.VersionNo, ["revisionCode"] = f.RevisionCode, ["status"] = f.Status,
                ["sha256"] = f.Sha256, ["sizeBytes"] = f.SizeBytes, ["updatedAt"] = f.UpdatedAt?.ToString("o"),
            }).ToArray()));

        // A file's versions, the newest first: what the fetch offers (the current one by default).
        r.Query("convergeifc.versions", (q, a) =>
            new JsonArray(_server.Versions(Required(a, "containerId"), q.Cancellation).Select(v => (JsonNode)new JsonObject
            {
                ["versionNo"] = v.VersionNo, ["revisionCode"] = v.RevisionCode, ["sha256"] = v.Sha256, ["sizeBytes"] = v.SizeBytes,
                ["uploadedAt"] = v.UploadedAt?.ToString("o"), ["uploadedBy"] = v.UploadedBy, ["isCurrent"] = v.IsCurrent,
            }).ToArray()));

        // A path to export the IFC to before a send: a folder of its own under the system's temporary one, the file named as given.
        r.Query("convergeifc.tempPath", (_, a) => new JsonObject { ["path"] = ConvergeServer.TempPath((string?)a["name"]) });

        // The file at `path` (made by project.exportIfc) sent to a project: a new version of `containerId`, or a new file named `fileName`;
        // nothing is sent when the server already holds these bytes as the current version (`unchanged`). `discard`: the file removed after,
        // when it is one this module made (tempPath).
        r.Query("convergeifc.send", (q, a) =>
        {
            var path = HostFiles.Check(Required(a, "path"));
            try
            {
                var s = _server.Send(Required(a, "projectId"), path, (string?)a["fileName"], (string?)a["containerId"] is { Length: > 0 } c ? c : null, q.Progress, q.Cancellation);
                return new JsonObject
                {
                    ["id"] = s.Id, ["fileName"] = s.FileName, ["versionNo"] = s.VersionNo, ["revisionCode"] = s.RevisionCode, ["sha256"] = s.Sha256,
                    ["created"] = s.Created, ["unchanged"] = s.Unchanged,
                };
            }
            finally { if (a["discard"] is JsonValue d && d.TryGetValue<bool>(out var yes) && yes) ConvergeServer.Discard(path); }
        });

        // A version (the file's current one when versionNo is left out) downloaded to a file of this computer, its checksum checked (an
        // .ifczip unpacked): to `path` (keptPath on the desktop), else to a file of this module's own (discard); the interface then hands
        // it to the IFC import.
        r.Query("convergeifc.fetch", (q, a) =>
        {
            var to = (string?)a["path"] is { Length: > 0 } p ? HostFiles.Check(p) : null;
            var f = _server.Fetch(Required(a, "containerId"), a["versionNo"] is JsonValue v && v.TryGetValue<int>(out var n) ? n : null, q.Progress, q.Cancellation, to);
            return new JsonObject
            {
                ["path"] = f.Path, ["fileName"] = f.FileName, ["sha256"] = f.Sha256, ["versionNo"] = f.VersionNo, ["revisionCode"] = f.RevisionCode,
            };
        });

        // The picture the server keeps of a model, as a data URL (null when it has none yet): what the Get dialog shows of the chosen file.
        r.Query("convergeifc.preview", (q, a) => new JsonObject { ["image"] = _server.Preview(Required(a, "containerId"), q.Cancellation) });

        // The project's floor plans and sections that Send can carry along as DXF; problem: why a section will not be placed in the model.
        r.Query("convergeifc.drawings", (q, _) =>
            new JsonArray(ConvergeDrawings.List(q).Select(d => (JsonNode)new JsonObject
            {
                ["id"] = d.Id, ["name"] = d.Name, ["kind"] = d.Kind, ["storey"] = d.Storey, ["problem"] = d.Problem,
            }).ToArray()));

        // Views sent with a model as DXF: each written, sent to the project as a new file or a new version of the one sent before (found
        // by its name: <model>_<view>.dxf), and placed in the model `modelId` (the IFC just sent) where it lies. One result per view; a
        // view that fails says why and the others go on.
        r.Query("convergeifc.sendDrawings", (q, a) =>
        {
            var projectId = Required(a, "projectId");
            var modelId = Required(a, "modelId");
            var modelName = Required(a, "modelFileName");
            var ids = (a["views"] as JsonArray ?? []).Select(v => (string?)v).OfType<string>().Distinct().ToList();
            var onServer = _server.AllFiles(projectId, q.Cancellation);
            var results = new JsonArray();
            var n = 0;
            foreach (var id in ids)
            {
                q.Cancellation.ThrowIfCancellationRequested();
                q.Progress?.Invoke("Sending drawings", n++, ids.Count);
                var result = new JsonObject { ["view"] = id };
                results.Add(result);
                var view = ConvergeDrawings.Find(q, id);
                if (view == null) { result["error"] = "There is no such plan or section."; continue; }
                var name = ConvergeDrawings.FileName(modelName, view.Name);
                result["name"] = view.Name;
                result["fileName"] = name;
                var path = ConvergeServer.TempPath(name);
                try
                {
                    File.WriteAllBytes(path, ConvergeDrawings.Dxf(q, view));
                    var was = onServer.FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase));
                    var sent = _server.Send(projectId, path, name, was?.Id, null, q.Cancellation);
                    result["id"] = sent.Id; result["revisionCode"] = sent.RevisionCode; result["unchanged"] = sent.Unchanged;
                    switch (ConvergeDrawings.Place(q, view))
                    {
                        case PlanPlace p: _server.PlacePlan(projectId, sent.Id, modelId, p.Rotation, p.Elevation, q.Cancellation); result["placed"] = true; break;
                        case SectionPlace s:
                            var placed = _server.PlaceSection(projectId, sent.Id, modelId, s.Origin, s.Run, s.Look, s.Depth, s.Levels, s.Z0, q.Cancellation);
                            result["placed"] = placed;
                            if (!placed) result["note"] = "This server cannot place sections in the model yet: the section is sent as a drawing.";
                            break;
                        default: result["placed"] = false; result["note"] = ConvergeDrawings.SectionProblem(q, view); break;
                    }
                }
                catch (CommandException e) { result["error"] = e.Message; }
                finally { ConvergeServer.Discard(path); }
            }
            q.Progress?.Invoke("Sending drawings", ids.Count, ids.Count);
            return results;
        });

        // The project's own file (ConvergeNative) kept next to the IFC: `data` (base64, from project.saveBytes) written to a file of this module's
        // own, sent as <model>.lapin (a new file, or a new version of the one sent before, found by its name), the file removed after.
        r.Query("convergeifc.sendNative", (q, a) =>
        {
            var projectId = Required(a, "projectId");
            var name = Required(a, "fileName");
            byte[] data;
            try { data = Convert.FromBase64String(Required(a, "data")); }
            catch (FormatException) { throw new CommandException("The project's file is damaged."); }
            var path = ConvergeServer.TempPath(name);
            try
            {
                File.WriteAllBytes(path, data);
                var was = _server.AllFiles(projectId, q.Cancellation).FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase));
                var s = _server.Send(projectId, path, name, was?.Id, q.Progress, q.Cancellation);
                return new JsonObject { ["id"] = s.Id, ["fileName"] = s.FileName, ["revisionCode"] = s.RevisionCode, ["created"] = s.Created, ["unchanged"] = s.Unchanged };
            }
            finally { ConvergeServer.Discard(path); }
        });

        // The Lapin file that goes with a version of an IFC file (null when there is none): {id, versionNo, revisionCode, fileName}.
        r.Query("convergeifc.nativeFor", (q, a) =>
        {
            var containerId = Required(a, "containerId");
            if (a["versionNo"] is not JsonValue v || !v.TryGetValue<int>(out var versionNo)) throw new CommandException("Which version?");
            var ifc = _server.GetFile(containerId, q.Cancellation);
            var name = ConvergeNative.FileName(ifc.FileName);
            var projectId = Required(a, "projectId");
            var native = _server.AllFiles(projectId, q.Cancellation).FirstOrDefault(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase));
            if (native == null) return null;
            var hit = ConvergeNative.Match(_server.Versions(containerId, q.Cancellation), _server.Versions(native.Id, q.Cancellation), versionNo);
            return hit == null ? null : new JsonObject { ["id"] = native.Id, ["fileName"] = native.FileName, ["versionNo"] = hit.VersionNo, ["revisionCode"] = hit.RevisionCode };
        });

        // A version of the Lapin file downloaded, its checksum checked, handed back as base64 for project.openBytes (nothing kept on disk).
        r.Query("convergeifc.fetchNative", (q, a) =>
        {
            if (a["versionNo"] is not JsonValue v || !v.TryGetValue<int>(out var versionNo)) throw new CommandException("Which version?");
            var f = _server.Fetch(Required(a, "containerId"), versionNo, q.Progress, q.Cancellation);
            try { return new JsonObject { ["name"] = f.FileName, ["data"] = Convert.ToBase64String(File.ReadAllBytes(f.Path)), ["revisionCode"] = f.RevisionCode }; }
            finally { ConvergeServer.Discard(f.Path); }
        });

        // The project's remarks (its BCF topics) sent to the server project's topics (BCF 3.0 API), each under its own GUID: new topics made, fields changed
        // here after the server's last change sent, comments and viewpoints the server lacks added (ConvergeIssues).
        r.Query("convergeifc.sendIssues", (q, a) =>
            ConvergeIssues.Send(_server, Required(a, "projectId"), Remarks.All(q.Model), q.Progress, q.Cancellation).ToJson());

        // The server project's BCF topics as a BCF file of this module's own (its GUIDs kept), for the interface to hand to Lapin's BCF
        // import (project.importBcf), which updates the remarks it knows and adds the others; then discarded.
        r.Query("convergeifc.issuesFile", (q, a) =>
        {
            var path = ConvergeServer.TempPath("issues.bcfzip");
            try
            {
                _server.IssuesFile(Required(a, "projectId"), path, q.Cancellation);
                byte[] ready;
                try { ready = ConvergeIssues.ForLapin(File.ReadAllBytes(path)); }
                catch (Exception e) when (e is not CommandException and not OperationCanceledException) { throw new CommandException($"The server's BCF file could not be read: {e.Message}"); }
                File.WriteAllBytes(path, ready);
            }
            catch { ConvergeServer.Discard(path); throw; }
            return new JsonObject { ["path"] = path };
        });

        // A Lapin file this connector kept, opened in a new Lapin window (this program, the file on its command line): the project open here is
        // left as it is. Lapin's extensions have no call that opens a project in the window they run in.
        r.Query("convergeifc.openNative", (_, a) =>
        {
            var path = ConvergeNative.Kept((string?)a["path"], lapinOnly: true);
            var exe = ConvergeNative.LapinProgram() ?? throw new CommandException("Lapin's program was not found next to its engine: open the file with File → Open.");
            var start = new ProcessStartInfo(exe) { UseShellExecute = false };
            start.ArgumentList.Add(path);
            try { Process.Start(start); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new CommandException($"Lapin could not be started: {e.Message}"); }
            return new JsonObject { ["opened"] = path };
        });

        // A file this connector kept, shown in the system's file manager.
        r.Query("convergeifc.reveal", (_, a) =>
        {
            var path = ConvergeNative.Kept((string?)a["path"], lapinOnly: false);
            ProcessStartInfo start;
            if (OperatingSystem.IsWindows()) { start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false }; start.ArgumentList.Add($"/select,{path}"); }
            else start = new ProcessStartInfo(Path.GetDirectoryName(path)!) { UseShellExecute = true };
            try { Process.Start(start); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new CommandException($"The folder could not be shown: {e.Message}"); }
            return new JsonObject { ["shown"] = path };
        });

        // The server's sign-up or its API tokens page in the system's browser, for the sign-in (no other page, no other address).
        r.Query("convergeifc.openPage", (_, a) =>
        {
            var url = ConvergeServer.PageOf((string?)a["server"], (string?)a["page"]);
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { throw new CommandException($"The browser could not be opened: {e.Message}"); }
            return new JsonObject { ["opened"] = url };
        });

        // Where Get keeps a server file on this computer (no save box): a folder of this module's own per file, the same for every version.
        r.Query("convergeifc.keptPath", (_, a) => new JsonObject { ["path"] = ConvergeServer.KeptPath(Required(a, "containerId"), (string?)a["fileName"]) });

        // A file this module made or fetched removed (any other path is left alone).
        r.Query("convergeifc.discard", (_, a) => new JsonObject { ["discarded"] = ConvergeServer.Discard((string?)a["path"]) });
    }

    static string Required(JsonObject a, string key) => (string?)a[key] is { Length: > 0 } v ? v : throw new CommandException($"Which {key}?");

    static JsonObject AccountJson(ConvergeAccount a) => new() { ["server"] = a.Server, ["name"] = a.Name, ["email"] = a.Email };
}
