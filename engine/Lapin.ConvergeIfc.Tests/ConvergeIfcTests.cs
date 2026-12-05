using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Lapin.ConvergeIfc;
using Lapin.Platform;
using Lapin.Platform.Cde.Remarks;
using Lapin.Protocol;

namespace Lapin.ConvergeIfc.Tests;

/// <summary>A session with the connector alone.</summary>
sealed class Fixture(ILapinModule module)
{
    public Session Session { get; } = new(ModuleCatalog.Create([module]), new ProductManifest("test", "Test", ["core", module.Id]));
}

/// <summary>
/// The Converge IFC connector (docs/user.md): sign in, the projects and IFC files, a file sent as a new file or a new
/// version, a version fetched, against an in-memory server that answers as ifc-hub does (same routes, same fields, same refusals).
/// </summary>
public sealed class ConvergeIfcTests
{
    sealed class Container(string id, string project, string name)
    {
        public string Id = id, Project = project, Name = name, DocType = "ifc";
        public List<byte[]> Versions = [];
        /// <summary>The picture the server keeps of it (the viewer's), or none.</summary>
        public byte[]? Picture;
    }

    /// <summary>ifc-hub's API in memory: /api/v1/me, projects and their containers, versions, downloads.</summary>
    sealed class FakeHub : HttpMessageHandler
    {
        public const string Token = "ifch_good";
        public string[] Roles = ["author"];
        public readonly List<string> Calls = [];
        public readonly Dictionary<string, Container> Containers = [];
        /// <summary>When set, the bytes every download serves instead of the true ones (a damaged transfer).</summary>
        public byte[]? Damaged;
        /// <summary>When set, a download answers with this status and a body that never arrives.</summary>
        public HttpStatusCode? Stalls;
        /// <summary>When set, a new version is refused as ifc-hub refuses it before reading the upload: the reason under "detail" alone.</summary>
        public string? Issued;
        /// <summary>The account's role in the default workspace ("admin" may make projects there).</summary>
        public string WorkspaceRole = "member";
        /// <summary>Projects made through the API, listed under /me after HALL.</summary>
        public readonly List<(string Id, string Code, string Name)> Made = [];
        /// <summary>The placements asked for: the route's last part (align, section), the file, the body.</summary>
        public readonly List<(string Kind, string File, JsonObject Body)> Placed = [];
        /// <summary>When set, the server is one from before sections could be placed: FastAPI's own 404 for the route.</summary>
        public bool NoSections;
        /// <summary>The project's BCF topics (by GUID), each with its comments and viewpoints, as ifc-hub's BCF 3.0 API keeps them.</summary>
        public readonly Dictionary<string, JsonObject> Topics = [];
        public readonly Dictionary<string, List<JsonObject>> Comments = [], Viewpoints = [];
        /// <summary>When set, writes to the issues are refused as for a viewer.</summary>
        public bool IssuesReadOnly;

        public Container Add(string name, params byte[][] versions)
        {
            var c = new Container($"c{Containers.Count + 1}", "p1", name);
            c.Versions.AddRange(versions);
            Containers[c.Id] = c;
            return c;
        }

        static string Sha(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));

        static JsonObject Json(Container c) => new()
        {
            ["container_id"] = c.Id, ["project_id"] = c.Project, ["filename"] = c.Name, ["doc_type"] = c.DocType, ["status"] = "WIP",
            ["version_no"] = c.Versions.Count, ["revision_code"] = $"P01.{c.Versions.Count}", ["sha256"] = Sha(c.Versions[^1]),
            ["size_bytes"] = c.Versions[^1].Length, ["updated_at"] = "2026-11-25T10:00:00+00:00",
        };

        static HttpResponseMessage Reply(HttpStatusCode code, JsonNode body) =>
            new(code) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

        static HttpResponseMessage Refuse(HttpStatusCode code, string message) => Reply(code, new JsonObject { ["message"] = message, ["detail"] = message });

        static byte[] Upload(HttpRequestMessage request)
        {
            var form = (MultipartFormDataContent)request.Content!;
            foreach (var part in form)
                if (part.Headers.ContentDisposition?.Name?.Trim('"') == "file") return part.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            throw new InvalidOperationException("no file part");
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(Handle(request));

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) => Handle(request);

        HttpResponseMessage Bcf(HttpRequestMessage request, string rest)
        {
            JsonObject Body() => JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
            var write = request.Method != HttpMethod.Get;
            if (write && IssuesReadOnly) return Refuse(HttpStatusCode.Forbidden, "Your role does not allow this");
            if (rest == "/extensions" && request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, JsonNode.Parse("""{"topic_status":["Open","In Progress","Closed","ReOpened"],"topic_type":["Issue","Clash","Request","Remark"],"priority":["Low","Normal","High","Critical"]}""")!);
            if (rest == "/topics" && request.Method == HttpMethod.Post)
            {
                var t = Body();
                var g = (string)t["guid"]!;
                if (Topics.ContainsKey(g)) return Refuse(HttpStatusCode.Conflict, "A topic with this guid already exists");
                t["creation_date"] = "2026-12-04T10:00:00+00:00";
                Topics[g] = t; Comments[g] = []; Viewpoints[g] = [];
                return Reply(HttpStatusCode.Created, t);
            }
            var m = Regex.Match(rest, @"^/topics/(?<g>[^/]+)(?<sub>/.*)?$");
            if (!m.Success || !Topics.TryGetValue(m.Groups["g"].Value, out var topic)) return Refuse(HttpStatusCode.NotFound, "Topic not found");
            var guid = m.Groups["g"].Value;
            var sub = m.Groups["sub"].Value;
            if (sub == "" && request.Method == HttpMethod.Get) return Reply(HttpStatusCode.OK, topic.DeepClone());
            if (sub == "" && request.Method == HttpMethod.Put)
            {
                foreach (var (k, v) in Body()) topic[k] = v?.DeepClone();
                topic["modified_date"] = "2026-12-04T12:00:00+00:00";
                return Reply(HttpStatusCode.OK, topic.DeepClone());
            }
            var list = sub == "/comments" ? Comments[guid] : sub == "/viewpoints" ? Viewpoints[guid] : null;
            if (list != null && request.Method == HttpMethod.Get) return Reply(HttpStatusCode.OK, new JsonArray([.. list.Select(x => (JsonNode)x.DeepClone())]));
            if (list != null && request.Method == HttpMethod.Post)
            {
                var item = Body();
                if (list.Any(x => (string?)x["guid"] == (string?)item["guid"])) return Refuse(HttpStatusCode.Conflict, "already exists");
                list.Add(item);
                return Reply(HttpStatusCode.Created, item.DeepClone());
            }
            var c = Regex.Match(sub, @"^/comments/(?<c>[^/]+)$");
            if (c.Success && request.Method == HttpMethod.Put && Comments[guid].FirstOrDefault(x => (string?)x["guid"] == c.Groups["c"].Value) is { } had)
            {
                had["comment"] = Body()["comment"]!.DeepClone();
                had["modified_date"] = "2026-12-04T12:00:00+00:00";
                return Reply(HttpStatusCode.OK, had.DeepClone());
            }
            return Refuse(HttpStatusCode.NotFound, "Not found");
        }

        HttpResponseMessage Handle(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            Calls.Add($"{request.Method} {path}");
            if (request.Headers.Authorization?.Parameter != Token) return Refuse(HttpStatusCode.Unauthorized, "Not signed in");
            if (request.Method == HttpMethod.Get && path == "/api/v1/me")
                return Reply(HttpStatusCode.OK, new JsonObject
                {
                    ["email"] = "ana@firm.ro", ["name"] = "Ana",
                    ["projects"] = new JsonArray([new JsonObject { ["project_id"] = "p1", ["code"] = "HALL", ["name"] = "Hall", ["roles"] = new JsonArray(Roles.Select(r => (JsonNode)r).ToArray()) },
                        .. Made.Select(p => (JsonNode)new JsonObject { ["project_id"] = p.Id, ["code"] = p.Code, ["name"] = p.Name, ["roles"] = new JsonArray("information_manager", "author") })]),
                });
            if (request.Method == HttpMethod.Get && path == "/api/v1/workspaces")
                return Reply(HttpStatusCode.OK, new JsonArray(
                    new JsonObject { ["id"] = "w1", ["name"] = "Default", ["is_default"] = true, ["your_role"] = WorkspaceRole, ["restricted"] = false },
                    new JsonObject { ["id"] = "w2", ["name"] = "Other", ["is_default"] = false, ["your_role"] = "member", ["restricted"] = false }));
            if (request.Method == HttpMethod.Post && path == "/api/v1/projects")
            {
                var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
                if (WorkspaceRole != "admin" || (string?)body["workspace_id"] != "w1") return Refuse(HttpStatusCode.Forbidden, "Only an admin of the workspace can create projects in it");
                var code = (string)body["code"]!;
                if (code == "HALL" || Made.Any(p => p.Code == code)) return Refuse(HttpStatusCode.Conflict, "A project with this code already exists");
                var made = ($"p{Made.Count + 2}", code, (string)body["name"]!);
                Made.Add(made);
                return Reply(HttpStatusCode.Created, new JsonObject { ["project_id"] = made.Item1, ["code"] = made.code, ["name"] = made.Item3 });
            }
            if (path == "/api/v1/bcf/projects/p1/export" && request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(BcfWriter.Write(new BcfFile("2.1", [new BcfTopic(Guid.Parse("6f1c2a5e-0000-4000-8000-000000000001"), "Door", null, "Issue", "In Progress", "Normal", 1, "2026-12-04T09:00:00Z", "ana@firm.ro", null, null, null, null, null, [], [], [])]))) };
            var b = Regex.Match(path, @"^/bcf/3.0/projects/p1(?<rest>/.*)$");
            if (b.Success) return Bcf(request, b.Groups["rest"].Value);
            var d = Regex.Match(path, @"^/api/v1/projects/(?<p>[^/]+)/documents/(?<c>[^/]+)/(?<k>align|section)$");
            if (d.Success && request.Method == HttpMethod.Post)
            {
                if (d.Groups["k"].Value == "section" && NoSections) return Reply(HttpStatusCode.NotFound, new JsonObject { ["detail"] = "Not Found" });
                if (!Containers.ContainsKey(d.Groups["c"].Value)) return Refuse(HttpStatusCode.NotFound, "Document not found");
                var body = JsonNode.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult())!.AsObject();
                if (!Containers.TryGetValue((string)body["model_id"]!, out var model) || model.DocType != "ifc") return Refuse(HttpStatusCode.UnprocessableEntity, "model_id is not an IFC model of this project");
                Placed.Add((d.Groups["k"].Value, d.Groups["c"].Value, body));
                return Reply(HttpStatusCode.OK, new JsonObject { ["ok"] = true });
            }
            var m = Regex.Match(path, @"^/api/v1/projects/(?<p>[^/]+)/containers$");
            if (m.Success)
            {
                if (request.Method == HttpMethod.Get)
                    return Reply(HttpStatusCode.OK, new JsonArray(Containers.Values.Where(c => c.Project == m.Groups["p"].Value).Select(c => (JsonNode)Json(c)).ToArray()));
                if (!Roles.Any(r => r is "author" or "reviewer" or "approver")) return Refuse(HttpStatusCode.Forbidden, "Requires the author, reviewer or approver role on this project");
                var bytes = Upload(request);
                var name = request.Content is MultipartFormDataContent f ? f.First().Headers.ContentDisposition!.FileName!.Trim('"') : "";
                if (Containers.Values.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
                    return Refuse(HttpStatusCode.Conflict, "A file with this name already exists in the project; upload a new version of it instead");
                var c = Add(name, bytes);
                return Reply(HttpStatusCode.Created, Json(c));
            }
            m = Regex.Match(path, @"^/api/v1/containers/(?<c>[^/]+)(?<rest>/.*)?$");
            if (!m.Success || !Containers.TryGetValue(m.Groups["c"].Value, out var box)) return Refuse(HttpStatusCode.NotFound, "Container not found");
            var rest = m.Groups["rest"].Value;
            if (rest == "" && request.Method == HttpMethod.Get) return Reply(HttpStatusCode.OK, Json(box));
            if (rest == "/versions" && request.Method == HttpMethod.Get)
                return Reply(HttpStatusCode.OK, new JsonArray(Enumerable.Range(1, box.Versions.Count).Reverse().Select(n => (JsonNode)new JsonObject
                {
                    ["version_no"] = n, ["size_bytes"] = box.Versions[n - 1].Length, ["sha256"] = Sha(box.Versions[n - 1]), ["revision_code"] = $"P01.{n}",
                    ["uploaded_at"] = "2026-11-25T10:00:00+00:00", ["uploaded_by"] = "ana@firm.ro", ["is_current"] = n == box.Versions.Count,
                }).ToArray()));
            if (rest == "/versions" && request.Method == HttpMethod.Post)
            {
                if (Issued != null) return Reply(HttpStatusCode.Conflict, new JsonObject { ["detail"] = Issued });
                if (!Roles.Any(r => r is "author" or "reviewer" or "approver")) return Refuse(HttpStatusCode.Forbidden, "Requires the author, reviewer or approver role on this project");
                var bytes = Upload(request);
                if (Sha(bytes) == Sha(box.Versions[^1])) return Refuse(HttpStatusCode.Conflict, "This file is identical to the current version");
                box.Versions.Add(bytes);
                return Reply(HttpStatusCode.Created, Json(box));
            }
            var v = Regex.Match(rest, @"^/versions/(?<n>\d+)/file$");
            if (v.Success && request.Method == HttpMethod.Get)
            {
                var n = int.Parse(v.Groups["n"].Value);
                if (n < 1 || n > box.Versions.Count) return Refuse(HttpStatusCode.NotFound, "Not found");
                if (Stalls is { } status) return new HttpResponseMessage(status) { Content = new StreamContent(new Stalled()) };
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Damaged ?? box.Versions[n - 1]) };
            }
            if (rest == "/thumbnail" && request.Method == HttpMethod.Get)
                return box.Picture == null ? Refuse(HttpStatusCode.NotFound, "No picture of this model yet")
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(box.Picture) { Headers = { ContentType = new("image/png") } } };
            return Refuse(HttpStatusCode.NotFound, "Not found");
        }
    }

    static (Fixture F, FakeHub Hub) Signed(Action<FakeHub>? arrange = null)
    {
        var hub = new FakeHub();
        arrange?.Invoke(hub);
        var f = new Fixture(new ConvergeIfcModule(hub));
        f.Session.Query("convergeifc.setAccount", new JsonObject { ["server"] = "https://cde.firm.ro", ["token"] = FakeHub.Token });
        return (f, hub);
    }

    static string Made(Fixture f, string name, string text)
    {
        var path = (string)f.Session.Query("convergeifc.tempPath", new JsonObject { ["name"] = name })!["path"]!;
        File.WriteAllText(path, text);
        return path;
    }

    static JsonNode Send(Fixture f, string path, string? name = null, string? containerId = null, bool discard = true)
    {
        var a = new JsonObject { ["projectId"] = "p1", ["path"] = path, ["discard"] = discard };
        if (name != null) a["fileName"] = name;
        if (containerId != null) a["containerId"] = containerId;
        return f.Session.Query("convergeifc.send", a)!;
    }

    [Fact]
    public void A_server_is_an_address_over_https_and_its_calls_are_the_hosts_alone()
    {
        Assert.Equal("https://cde.firm.ro", ConvergeServer.ServerOf(" cde.firm.ro/ "));
        Assert.Equal("https://cde.firm.ro", ConvergeServer.ServerOf("https://cde.firm.ro/api/v1"));
        Assert.Equal("http://127.0.0.1:8090", ConvergeServer.ServerOf("http://127.0.0.1:8090/x"));
        Assert.Throws<CommandException>(() => ConvergeServer.ServerOf(""));
        Assert.Throws<CommandException>(() => ConvergeServer.ServerOf("ftp://x"));
        Assert.Throws<CommandException>(() => ConvergeServer.ServerOf("http://cde.firm.ro"));
        // No guest of a shared session calls any of them: the module keeps its whole namespace to the host.
        var catalog = ModuleCatalog.Create([new ConvergeIfcModule()]);
        foreach (var q in new[] { "convergeifc.send", "convergeifc.fetch", "convergeifc.setAccount", "convergeifc.accounts", "convergeifc.projects", "convergeifc.files", "convergeifc.versions", "convergeifc.tempPath", "convergeifc.keptPath", "convergeifc.preview", "convergeifc.workspaces", "convergeifc.createProject", "convergeifc.drawings", "convergeifc.sendDrawings", "convergeifc.sendIssues", "convergeifc.issuesFile", "convergeifc.openPage", "convergeifc.discard" })
            Assert.True(catalog.IsHostOnly(q), q);
    }

    [Fact]
    public void A_project_is_made_where_the_account_may_and_can_be_sent_to_at_once()
    {
        var (f, hub) = Signed(h => h.WorkspaceRole = "admin");
        var ws = f.Session.Query("convergeifc.workspaces", [])!.AsArray();
        Assert.Equal([true, false], ws.Select(w => (bool)w!["canCreate"]!));
        var made = f.Session.Query("convergeifc.createProject", new JsonObject { ["code"] = " villa2 ", ["name"] = " Villa ", ["workspaceId"] = "w1" })!;
        Assert.Equal("VILLA2", (string?)made["code"]);
        Assert.Equal("Villa", (string?)made["name"]);
        Assert.True((bool)made["canUpload"]!);
        Assert.Contains(f.Session.Query("convergeifc.projects", [])!.AsArray(), p => (string?)p!["code"] == "VILLA2");
        // The server's refusals come through as it says them; a bad code never leaves this computer.
        Assert.Contains("already exists", Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.createProject", new JsonObject { ["code"] = "HALL", ["name"] = "x", ["workspaceId"] = "w1" })).Message);
        Assert.Contains("admin of the workspace", Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.createProject", new JsonObject { ["code"] = "AB", ["name"] = "x", ["workspaceId"] = "w2" })).Message);
        var calls = hub.Calls.Count;
        foreach (var bad in new[] { "A", "TOOLONGCODE", "A-B", "" })
            Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.createProject", new JsonObject { ["code"] = bad, ["name"] = "x" }));
        Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.createProject", new JsonObject { ["code"] = "OK", ["name"] = "  " }));
        Assert.Equal(calls, hub.Calls.Count);
    }

    [Fact]
    public void A_models_picture_comes_as_a_data_url_and_none_when_the_server_has_none()
    {
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        var (f, hub) = Signed();
        var pictured = hub.Add("Hall.ifc", "v1"u8.ToArray());
        pictured.Picture = png;
        var bare = hub.Add("House.ifc", "v1"u8.ToArray());
        var odd = hub.Add("Shed.ifc", "v1"u8.ToArray());
        odd.Picture = "<svg onload=alert(1)>"u8.ToArray();
        JsonNode? Image(string id) => f.Session.Query("convergeifc.preview", new JsonObject { ["containerId"] = id })!["image"];
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(png), (string?)Image(pictured.Id));
        Assert.Null(Image(bare.Id));
        // Only a PNG or a JPEG, whatever the server calls it.
        Assert.Null(Image(odd.Id));
        Assert.Equal("image/jpeg", ConvergeServer.PreviewMime([0xFF, 0xD8, 0xFF, 0xE0]));
    }

    [Fact]
    public void The_sign_in_opens_only_the_servers_sign_up_and_token_pages()
    {
        Assert.Equal("https://next.converge.ing/app#/signup", ConvergeServer.PageOf("next.converge.ing/", "signup"));
        Assert.Equal("https://cde.firm.ro/app#/account", ConvergeServer.PageOf("https://cde.firm.ro/some/path", "tokens"));
        Assert.Throws<CommandException>(() => ConvergeServer.PageOf("https://cde.firm.ro", "admin"));
        Assert.Throws<CommandException>(() => ConvergeServer.PageOf("", "signup"));
        Assert.Throws<CommandException>(() => ConvergeServer.PageOf("http://cde.firm.ro", "signup"));
        Assert.Throws<CommandException>(() => ConvergeServer.PageOf("file:///C:/Windows/system32/calc.exe", "signup"));
    }

    [Fact]
    public void A_server_file_is_kept_in_one_place_for_every_version()
    {
        var f = new Fixture(new ConvergeIfcModule());
        string Kept(string id, string name) => (string)f.Session.Query("convergeifc.keptPath", new JsonObject { ["containerId"] = id, ["fileName"] = name })!["path"]!;
        var one = Kept("c-keep-test", "Hall.ifc");
        try
        {
            Assert.Equal(one, Kept("c-keep-test", "Hall.ifc"));
            Assert.Equal(Path.Combine(ConvergeServer.KeptRoot, "c-keep-test", "Hall.ifc"), one);
            Assert.Equal("Hall.ifc", Path.GetFileName(Kept("c-keep-test", "Hall.ifczip")));
            // Neither the id nor the name leaves the folder.
            Assert.Equal(Path.GetDirectoryName(one), Path.GetDirectoryName(Path.GetFullPath(Kept("c-keep-test", "../../x.ifc"))));
            Assert.Equal(Path.GetDirectoryName(one), Path.GetDirectoryName(Path.GetFullPath(Kept("c-keep-test", ".."))));
            Assert.Throws<CommandException>(() => Kept("..", "x.ifc"));
            Assert.Throws<CommandException>(() => Kept("a/b", "x.ifc"));
            Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.keptPath", []));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(one)!, true);
        }
    }

    [Fact]
    public void Nothing_is_asked_of_the_server_before_signing_in()
    {
        var hub = new FakeHub();
        var f = new Fixture(new ConvergeIfcModule(hub));
        Assert.Empty(f.Session.Query("convergeifc.accounts", [])!.AsArray());
        Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.projects", []));
        Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.files", new JsonObject { ["projectId"] = "p1" }));
        Assert.Empty(hub.Calls);
    }

    [Fact]
    public void A_wrong_token_is_refused_and_the_right_one_is_never_told_back()
    {
        var hub = new FakeHub();
        var f = new Fixture(new ConvergeIfcModule(hub));
        var bad = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.setAccount", new JsonObject { ["server"] = "https://cde.firm.ro", ["token"] = "ifch_wrong" }));
        Assert.Contains("token", bad.Message);
        Assert.Empty(f.Session.Query("convergeifc.accounts", [])!.AsArray());
        var account = f.Session.Query("convergeifc.setAccount", new JsonObject { ["server"] = "cde.firm.ro", ["token"] = $" {FakeHub.Token} " })!;
        Assert.Equal("https://cde.firm.ro", (string?)account["server"]);
        Assert.Equal("Ana", (string?)account["name"]);
        Assert.DoesNotContain(FakeHub.Token, f.Session.Query("convergeifc.accounts", [])!.ToJsonString());
        f.Session.Query("convergeifc.forgetAccount", []);
        Assert.Empty(f.Session.Query("convergeifc.accounts", [])!.AsArray());
        Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.projects", []));
    }

    [Fact]
    public void The_projects_say_whether_the_account_may_send_and_the_files_are_the_ifc_ones()
    {
        var (f, hub) = Signed(h => h.Roles = ["reviewer"]);
        hub.Add("b.ifc", "b1"u8.ToArray());
        hub.Add("A.ifc", "a1"u8.ToArray()).DocType = "ifc";
        var doc = hub.Add("notes.pdf", "pdf"u8.ToArray());
        doc.DocType = "document";
        var project = f.Session.Query("convergeifc.projects", [])!.AsArray().Single()!;
        Assert.Equal("HALL", (string?)project["code"]);
        Assert.True((bool)project["canUpload"]!);
        var files = f.Session.Query("convergeifc.files", new JsonObject { ["projectId"] = "p1" })!.AsArray();
        Assert.Equal(["A.ifc", "b.ifc"], files.Select(x => (string)x!["fileName"]!));
        Assert.Equal("P01.1", (string?)files[0]!["revisionCode"]);
    }

    [Fact]
    public void A_reader_of_a_project_cannot_send_and_is_told_why()
    {
        var (f, _) = Signed(h => h.Roles = ["information_manager"]);
        Assert.False((bool)f.Session.Query("convergeifc.projects", [])!.AsArray().Single()!["canUpload"]!);
        var path = Made(f, "Hall.ifc", "ISO-10303-21;");
        var e = Assert.Throws<CommandException>(() => Send(f, path, "Hall.ifc", discard: false));
        Assert.Contains("author", e.Message);
        Assert.True(File.Exists(path));
        ConvergeServer.Discard(path);
    }

    [Fact]
    public void A_new_file_is_made_then_each_change_is_a_new_version_and_the_same_bytes_send_nothing()
    {
        var (f, hub) = Signed();
        var first = Made(f, "Hall.ifc", "model one");
        var made = Send(f, first, "Hall.ifc");
        Assert.True((bool)made["created"]!);
        Assert.Equal("P01.1", (string?)made["revisionCode"]);
        Assert.False(File.Exists(first));
        var id = (string)made["id"]!;

        var second = Made(f, "Hall.ifc", "model two");
        var revised = Send(f, second, containerId: id);
        Assert.False((bool)revised["created"]!);
        Assert.Equal(2, (int)revised["versionNo"]!);
        Assert.Equal("P01.2", (string?)revised["revisionCode"]);

        hub.Calls.Clear();
        var again = Send(f, Made(f, "Hall.ifc", "model two"), containerId: id);
        Assert.True((bool)again["unchanged"]!);
        Assert.Equal(2, (int)again["versionNo"]!);
        Assert.DoesNotContain(hub.Calls, c => c.StartsWith("POST"));
        Assert.Equal(2, hub.Containers[id].Versions.Count);
    }

    [Fact]
    public void An_upload_refused_with_a_detail_alone_still_says_why()
    {
        var (f, hub) = Signed(h => h.Issued = "It is Published: an issued file cannot be changed.");
        var c = hub.Add("Hall.ifc", [1, 2, 3]);
        var path = Made(f, "Hall.ifc", "another");
        var e = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.send", new JsonObject { ["projectId"] = "p1", ["path"] = path, ["containerId"] = c.Id, ["discard"] = true }));
        Assert.Contains("an issued file cannot be changed", e.Message);
        Assert.Single(c.Versions);
    }

    [Fact]
    public void A_name_the_project_already_holds_is_refused_as_a_new_file_with_the_servers_words()
    {
        var (f, hub) = Signed();
        hub.Add("Hall.ifc", "x"u8.ToArray());
        var path = Made(f, "Hall.ifc", "model");
        var e = Assert.Throws<CommandException>(() => Send(f, path, "hall.IFC", discard: false));
        Assert.Contains("already exists", e.Message);
        Assert.Single(hub.Containers);
        ConvergeServer.Discard(path);
    }

    [Fact]
    public void A_send_needs_a_name_or_a_file_to_add_a_version_to()
    {
        var (f, _) = Signed();
        var path = Made(f, "Hall.ifc", "model");
        Assert.Throws<CommandException>(() => Send(f, path, discard: false));
        Assert.Throws<CommandException>(() => Send(f, Path.Combine(Path.GetTempPath(), "no-such-file.ifc"), "x.ifc"));
        ConvergeServer.Discard(path);
    }

    [Fact]
    public void A_version_is_fetched_whole_with_its_checksum_checked_and_cleared_away_after()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifc", "old model"u8.ToArray(), "new model"u8.ToArray());
        var versions = f.Session.Query("convergeifc.versions", new JsonObject { ["containerId"] = c.Id })!.AsArray();
        Assert.Equal([2, 1], versions.Select(v => (int)v!["versionNo"]!));
        Assert.True((bool)versions[0]!["isCurrent"]!);

        var current = f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id })!;
        Assert.Equal("Hall.ifc", (string?)current["fileName"]);
        Assert.Equal(2, (int)current["versionNo"]!);
        Assert.Equal("new model", File.ReadAllText((string)current["path"]!));
        var older = f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["versionNo"] = 1 })!;
        Assert.Equal("old model", File.ReadAllText((string)older["path"]!));

        foreach (var got in new[] { current, older })
        {
            var path = (string)got["path"]!;
            Assert.True((bool)f.Session.Query("convergeifc.discard", new JsonObject { ["path"] = path })!["discarded"]!);
            Assert.False(File.Exists(path));
            Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
        }
        Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["versionNo"] = 9 }));
    }

    [Fact]
    public void A_damaged_download_is_refused_and_nothing_is_left_on_disk()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifc", "the model"u8.ToArray());
        hub.Damaged = "the mo"u8.ToArray();
        var before = Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0;
        var e = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id }));
        Assert.Contains("damaged", e.Message);
        Assert.Equal(before, Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0);
    }

    [Fact]
    public void A_version_saved_to_the_users_place_replaces_it_only_once_it_has_arrived_whole()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifc", "old model"u8.ToArray(), "new model"u8.ToArray());
        var place = Path.Combine(Path.GetTempPath(), $"lapin-converge-test-{Guid.NewGuid():N}.ifc");
        try
        {
            var got = f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["versionNo"] = 1, ["path"] = place })!;
            Assert.Equal(place, (string?)got["path"]);
            Assert.Equal("old model", File.ReadAllText(place));

            hub.Damaged = "torn"u8.ToArray();
            Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["path"] = place }));
            Assert.Equal("old model", File.ReadAllText(place));

            hub.Damaged = null;
            f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["path"] = place });
            Assert.Equal("new model", File.ReadAllText(place));
            // The user's file is not the connector's to remove.
            Assert.False((bool)f.Session.Query("convergeifc.discard", new JsonObject { ["path"] = place })!["discarded"]!);
            Assert.True(File.Exists(place));
        }
        finally { File.Delete(place); }
    }

    [Fact]
    public void A_download_larger_than_the_version_is_stopped_before_it_is_written_and_leaves_nothing()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifc", "the model"u8.ToArray());
        hub.Damaged = "the model and more than the server said"u8.ToArray();
        var place = Path.Combine(Path.GetTempPath(), $"lapin-converge-test-{Guid.NewGuid():N}.ifc");
        try
        {
            File.WriteAllText(place, "what was there");
            var before = Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0;
            var e = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["path"] = place }));
            Assert.Contains("more than the file's size", e.Message);
            Assert.Equal("what was there", File.ReadAllText(place));
            Assert.Equal(before, Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0);
        }
        finally { File.Delete(place); }
    }

    /// <summary>A body that never arrives: only a read that listens to the cancellation can be left. (A plain read gives up after a while, so a test fails rather than hangs.)</summary>
    sealed class Stalled : Stream
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            Thread.Sleep(TimeSpan.FromSeconds(10));
            throw new IOException("the read could not be stopped");
        }
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return 0;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public void A_download_that_stalls_is_stopped_when_asked_and_leaves_nothing(HttpStatusCode status)
    {
        var hub = new FakeHub();
        var c = hub.Add("Hall.ifc", "the model"u8.ToArray());
        var server = new ConvergeServer(hub);
        server.SignIn("https://cde.firm.ro", FakeHub.Token, CancellationToken.None);
        hub.Stalls = status;
        var before = Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0;
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var e = Assert.Throws<CommandException>(() => server.Fetch(c.Id, null, null, stop.Token));
        Assert.Contains("Stopped", e.Message);
        Assert.Equal(before, Directory.Exists(ConvergeServer.TempRoot) ? Directory.GetDirectories(ConvergeServer.TempRoot).Length : 0);
    }

    [Fact]
    public void Saving_to_the_users_place_leaves_nothing_beside_it_whether_it_works_or_not()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifc", "the model"u8.ToArray());
        var folder = Directory.CreateTempSubdirectory("lapin-converge-test-").FullName;
        try
        {
            var place = Path.Combine(folder, "Hall.ifc");
            File.WriteAllText(place, "older");
            f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["path"] = place });
            Assert.Equal("the model", File.ReadAllText(place));
            Assert.Equal([place], Directory.GetFiles(folder));

            // A place that cannot be written over (a folder stands there): said, and no part file stays.
            var taken = Path.Combine(folder, "taken.ifc");
            Directory.CreateDirectory(taken);
            var e = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id, ["path"] = taken }));
            Assert.Contains("save the file", e.Message);
            Assert.Equal([place], Directory.GetFiles(folder));
        }
        finally { Directory.Delete(folder, true); }
    }

    static byte[] Zip(params (string Name, string Text)[] entries)
    {
        var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open());
                w.Write(text);
            }
        return bytes.ToArray();
    }

    [Fact]
    public void An_ifczip_is_fetched_as_the_ifc_inside_it_whatever_its_entrys_name_says()
    {
        var (f, hub) = Signed();
        var c = hub.Add("Hall.ifczip", Zip(("readme.txt", "no"), ("../../escape.ifc", "the model inside")));
        var got = f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = c.Id })!;
        var path = (string)got["path"]!;
        Assert.Equal("Hall.ifc", Path.GetFileName(path));
        Assert.Equal("the model inside", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(Path.GetDirectoryName(path)!));
        Assert.True(ConvergeServer.Discard(path));

        var empty = hub.Add("Empty.ifczip", Zip(("readme.txt", "no")));
        Assert.Contains("no .ifc", Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = empty.Id })).Message);
        var broken = hub.Add("Broken.ifczip", "not a zip"u8.ToArray());
        Assert.Contains("damaged", Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = broken.Id })).Message);
    }

    [Fact]
    public void Only_files_the_connector_made_are_ever_removed()
    {
        var (f, _) = Signed();
        var other = Path.Combine(Path.GetTempPath(), $"lapin-converge-test-{Guid.NewGuid():N}.ifc");
        File.WriteAllText(other, "keep me");
        try
        {
            Assert.False(ConvergeServer.Discard(other));
            Assert.False((bool)f.Session.Query("convergeifc.discard", new JsonObject { ["path"] = other })!["discarded"]!);
            Assert.False(ConvergeServer.Discard(Path.Combine(ConvergeServer.TempRoot, "..", Path.GetFileName(other))));
            Assert.False(ConvergeServer.Discard(null));
            Assert.True(File.Exists(other));
            // Sent with `discard`, a file of another place stays too.
            Send(f, other, "Keep.ifc", discard: true);
            Assert.True(File.Exists(other));
        }
        finally { File.Delete(other); }
    }

    [Fact]
    public void A_server_that_is_not_one_is_told_so()
    {
        var f = new Fixture(new ConvergeIfcModule(new NotAServer()));
        var e = Assert.Throws<CommandException>(() => f.Session.Query("convergeifc.setAccount", new JsonObject { ["server"] = "https://example.com", ["token"] = "x" }));
        Assert.Contains("address", e.Message);
    }

    sealed class NotAServer : HttpMessageHandler
    {
        static HttpResponseMessage Page() => new(HttpStatusCode.OK) { Content = new StringContent("<html>hello</html>", Encoding.UTF8, "text/html") };
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(Page());
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct) => Page();
    }

    /// <summary>
    /// A real server: signed in, a file sent as a new file then as a new version, fetched back and compared. Runs only when
    /// LAPIN_CONVERGE_TEST_URL, LAPIN_CONVERGE_TEST_TOKEN and LAPIN_CONVERGE_TEST_PROJECT (a project the token may upload to) are set (never in CI).
    /// </summary>
    [Fact]
    public void Sent_to_a_real_server_the_versions_come_back_the_same()
    {
        var url = Environment.GetEnvironmentVariable("LAPIN_CONVERGE_TEST_URL");
        var token = Environment.GetEnvironmentVariable("LAPIN_CONVERGE_TEST_TOKEN");
        var project = Environment.GetEnvironmentVariable("LAPIN_CONVERGE_TEST_PROJECT");
        if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(token) || string.IsNullOrEmpty(project)) return;
        var f = new Fixture(new ConvergeIfcModule());
        f.Session.Query("convergeifc.setAccount", new JsonObject { ["server"] = url, ["token"] = token });
        var name = $"lapin-test-{DateTime.UtcNow:yyyyMMdd-HHmmss}.ifc";
        var one = Made(f, name, "ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\n#1=IFCPROJECT('1',$,$,$,$,$,$,$,$);\nENDSEC;\nEND-ISO-10303-21;\n");
        var made = f.Session.Query("convergeifc.send", new JsonObject { ["projectId"] = project, ["path"] = one, ["fileName"] = name, ["discard"] = true })!;
        Assert.True((bool)made["created"]!);
        var two = Made(f, name, "ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\n#1=IFCPROJECT('2',$,$,$,$,$,$,$,$);\nENDSEC;\nEND-ISO-10303-21;\n");
        var revised = f.Session.Query("convergeifc.send", new JsonObject { ["projectId"] = project, ["path"] = two, ["containerId"] = (string)made["id"]!, ["discard"] = true })!;
        Assert.Equal(2, (int)revised["versionNo"]!);
        var back = f.Session.Query("convergeifc.fetch", new JsonObject { ["containerId"] = (string)made["id"]!, ["versionNo"] = 1 })!;
        Assert.Contains("'1'", File.ReadAllText((string)back["path"]!));
        f.Session.Query("convergeifc.discard", new JsonObject { ["path"] = (string)back["path"]! });
    }

    [Fact]
    public void A_drawing_is_named_after_the_model_and_the_view()
    {
        Assert.Equal("House_Ground-floor.dxf", ConvergeDrawings.FileName("House.ifc", "Ground floor"));
        Assert.Equal("House_Section-A.dxf", ConvergeDrawings.FileName("House.ifc", " Section / A "));
        Assert.Equal("model_drawing.dxf", ConvergeDrawings.FileName(".ifc", "///"));
        Assert.Equal("Vila-2_Plan-1.dxf", ConvergeDrawings.FileName("Vila 2.ifc", "Plan..1".Replace("..", " ")));
    }

    [Fact]
    public void Plans_and_sections_are_placed_in_the_model_as_the_server_takes_them()
    {
        var hub = new FakeHub();
        var model = hub.Add("House.ifc", "ISO-10303-21;"u8.ToArray());
        var plan = hub.Add("House_Ground.dxf", "0 EOF"u8.ToArray()); plan.DocType = "drawing";
        var server = new ConvergeServer(hub);
        server.SignIn("https://cde.firm.ro", FakeHub.Token, default);

        Assert.Equal(["House.ifc", "House_Ground.dxf"], server.AllFiles("p1", default).Select(f => f.FileName));

        server.PlacePlan("p1", plan.Id, model.Id, -0.5, 3.0, default);
        var (kind, file, body) = hub.Placed[^1];
        Assert.Equal(("align", plan.Id), (kind, file));
        Assert.Equal(0.001, (double)body["transform"]!["scale"]!);
        Assert.Equal("model_m", (string)body["transform"]!["frame"]!);
        Assert.Equal(-0.5, (double)body["transform"]!["rotation_rad"]!);
        Assert.Equal(3.0, (double)body["elevation_z"]!);
        Assert.Equal(model.Id, (string)body["model_id"]!);
        Assert.True((bool)body["as_drawing"]!);

        Assert.True(server.PlaceSection("p1", plan.Id, model.Id, [2, -3], [0, 1], [-1, 0], null, [0.0, 3.0], 0.0, default));
        (kind, _, body) = hub.Placed[^1];
        Assert.Equal("section", kind);
        Assert.Equal([2.0, -3.0], body["origin"]!.AsArray().Select(n => (double)n!));
        Assert.Equal([0.0, 1.0], body["run"]!.AsArray().Select(n => (double)n!));
        Assert.Equal([-1.0, 0.0], body["look"]!.AsArray().Select(n => (double)n!));
        Assert.Null(body["depth_m"]);
        Assert.Equal(0.001, (double)body["unit"]!);

        // A server from before sections: sent, not placed, and no error.
        hub.NoSections = true;
        Assert.False(server.PlaceSection("p1", plan.Id, model.Id, [0, 0], [1, 0], [0, 1], 5, [0.0], 0.0, default));
        // A real refusal still says why.
        Assert.Contains("not an IFC model", Assert.Throws<CommandException>(() => server.PlacePlan("p1", plan.Id, plan.Id, 0, 0, default)).Message);
    }

    static BcfTopic Remark(Guid g, string title, string? status = "Open", string? modified = null, IReadOnlyList<BcfComment>? comments = null, IReadOnlyList<BcfViewpoint>? viewpoints = null) =>
        new(g, title, "A note", "Issue", status, "Normal", null, "2026-12-04T09:00:00Z", "ana@firm.ro", modified, null, null, null, null, ["Walls"], comments ?? [], viewpoints ?? []);

    [Fact]
    public void Remarks_go_to_the_server_under_their_own_guids_and_the_later_change_wins()
    {
        var hub = new FakeHub();
        var server = new ConvergeServer(hub);
        server.SignIn("https://cde.firm.ro", FakeHub.Token, default);
        var g1 = Guid.NewGuid();
        var vp = new BcfViewpoint(Guid.NewGuid(), new BcfCamera(true, new(1, 2, 3), new(0, 1, 0), new(0, 0, 1), 60, 10), ["2O2Fr$t4X7Zf8NOew3FLOH"], true, [], [], [], [0x89, 0x50, 0x4E, 0x47]);
        var c1 = new BcfComment(Guid.NewGuid(), "2026-12-04T09:05:00Z", "ana@firm.ro", "Please move the door", vp.Guid);
        var first = ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", comments: [c1], viewpoints: [vp])], null, default);
        Assert.Equal((1, 0, 1, 1), (first.Created, first.Updated, first.Comments, first.Viewpoints));
        Assert.Empty(first.Refused);
        var topic = hub.Topics[g1.ToString("D")];
        Assert.Equal("Door clash", (string)topic["title"]!);
        Assert.Equal(["Walls"], topic["labels"]!.AsArray().Select(x => (string)x!));
        Assert.Null(topic["assigned_to"]);
        var sentComment = hub.Comments[g1.ToString("D")].Single();
        Assert.Equal(c1.Guid.ToString("D"), (string)sentComment["guid"]!);
        Assert.Equal(vp.Guid.ToString("D"), (string)sentComment["viewpoint_guid"]!);
        var sentViewpoint = hub.Viewpoints[g1.ToString("D")].Single();
        Assert.Equal("2O2Fr$t4X7Zf8NOew3FLOH", (string)sentViewpoint["components"]!["selection"]![0]!["ifc_guid"]!);
        Assert.Equal("png", (string)sentViewpoint["snapshot"]!["snapshot_type"]!);
        Assert.Equal(60.0, (double)sentViewpoint["perspective_camera"]!["field_of_view"]!);

        // Sent again as it is: nothing changes, nothing doubles.
        var again = ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", comments: [c1], viewpoints: [vp])], null, default);
        Assert.Equal((0, 0, 1, 0, 0), (again.Created, again.Updated, again.Unchanged, again.Comments, again.Viewpoints));
        Assert.Single(hub.Comments[g1.ToString("D")]);

        // Closed here after the server's last change: sent. A new comment goes too.
        var c2 = new BcfComment(Guid.NewGuid(), "2026-12-04T13:00:00Z", "ana@firm.ro", "Done", null);
        var closed = ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", "Closed", "2026-12-04T13:00:00Z", [c1, c2], [vp])], null, default);
        Assert.Equal((1, 1), (closed.Updated, closed.Comments));
        Assert.Equal("Closed", (string)topic["topic_status"]!);

        // Changed on the server later than here: the server's stays.
        topic["topic_status"] = "Reopened"; topic["modified_date"] = "2026-12-04T15:00:00+00:00";
        var stale = ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", "Closed", "2026-12-04T13:00:00Z", [c1, c2], [vp])], null, default);
        Assert.Equal(1, stale.NewerOnServer);
        Assert.Equal("Reopened", (string)topic["topic_status"]!);

        // A comment edited here, after the server's copy: its text replaces the server's.
        var c1b = c1 with { Text = "Please move the door 20 cm", ModifiedDate = "2026-12-04T16:00:00Z" };
        ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", "Reopened", "2026-12-04T15:00:00Z", [c1b, c2], [vp])], null, default);
        Assert.Equal("Please move the door 20 cm", (string)hub.Comments[g1.ToString("D")].Single(c => (string)c["guid"]! == c1.Guid.ToString("D"))["comment"]!);

        // Lapin's "In progress" goes as the project spells it; "Resolved", which the project lacks, as it is.
        ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", "In progress", "2026-12-04T17:00:00Z", [c1b, c2], [vp])], null, default);
        Assert.Equal("In Progress", (string)topic["topic_status"]!);
        ConvergeIssues.Send(server, "p1", [Remark(g1, "Door clash", "Resolved", "2026-12-04T18:00:00Z", [c1b, c2], [vp])], null, default);
        Assert.Equal("Resolved", (string)topic["topic_status"]!);

        // A viewer sends nothing and is told why, topic by topic.
        hub.IssuesReadOnly = true;
        var refused = ConvergeIssues.Send(server, "p1", [Remark(Guid.NewGuid(), "Window")], null, default);
        Assert.Equal("Window", refused.Refused.Single().Title);
        Assert.Contains("does not allow", refused.Refused.Single().Reason);
    }

    [Fact]
    public void The_servers_bcf_file_reaches_lapin_spelled_as_lapin_spells()
    {
        var g = Guid.NewGuid();
        var file = new BcfFile("2.1", [Remark(g, "Door", "In Progress") with { Priority = "HIGH" }, Remark(Guid.NewGuid(), "Wall", "ReOpened")]);
        var read = BcfReader.Read(ConvergeIssues.ForLapin(BcfWriter.Write(file)));
        Assert.Equal(("In progress", "High"), (read.Topics.Single(t => t.Guid == g).Status, read.Topics.Single(t => t.Guid == g).Priority));
        Assert.Equal("ReOpened", read.Topics.Single(t => t.Title == "Wall").Status);
        Assert.Equal("In Progress", ConvergeIssues.Spelled("in progress", ["Open", "In Progress"]));
        Assert.Equal("Resolved", ConvergeIssues.Spelled("Resolved", ["Open", "In Progress"]));
    }

    [Fact]
    public void The_issues_of_a_project_come_as_a_bcf_file_of_the_modules_own()
    {
        var (f, _) = Signed();
        var path = (string)f.Session.Query("convergeifc.issuesFile", new JsonObject { ["projectId"] = "p1" })!["path"]!;
        Assert.StartsWith(ConvergeServer.TempRoot, path);
        Assert.Equal("In progress", BcfReader.Read(File.ReadAllBytes(path)).Topics.Single().Status);
        Assert.True((bool)f.Session.Query("convergeifc.discard", new JsonObject { ["path"] = path })!["discarded"]!);
    }

    [Fact]
    public void A_later_moment_and_the_same_fields_are_told_as_the_server_writes_them()
    {
        Assert.True(ConvergeIssues.Later("2026-12-04T13:00:00Z", "2026-12-04T12:59:59+00:00"));
        Assert.False(ConvergeIssues.Later("2026-12-04T13:00:00Z", "2026-12-04T14:00:00+01:00"));
        Assert.True(ConvergeIssues.Later("2026-12-04T13:00:00Z", null));
        Assert.False(ConvergeIssues.Later(null, "2026-12-04T13:00:00Z"));
        var mine = ConvergeIssues.FieldsOf(Remark(Guid.NewGuid(), "Door") with { DueDate = "2026-12-10" });
        var theirs = JsonNode.Parse("""{"title":"Door","description":"A note","topic_type":"Issue","topic_status":"Open","priority":"Normal","due_date":"2026-12-10T00:00:00+00:00","labels":["Walls"],"stage":""}""")!.AsObject();
        Assert.True(ConvergeIssues.Same(mine, theirs));
        theirs["labels"] = new JsonArray("Doors");
        Assert.False(ConvergeIssues.Same(mine, theirs));
    }
}
