using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Lapin.Platform.Cde.Remarks;

namespace Lapin.ConvergeIfc;

/// <summary>What a send of the remarks did: topics made, updated, left (the same, or newer on the server), comments and viewpoints added.</summary>
public sealed class IssuesSent
{
    public int Created, Updated, Unchanged, NewerOnServer, Comments, Viewpoints;
    public readonly List<(string Title, string Reason)> Refused = [];

    public JsonObject ToJson() => new()
    {
        ["created"] = Created, ["updated"] = Updated, ["unchanged"] = Unchanged, ["newerOnServer"] = NewerOnServer,
        ["comments"] = Comments, ["viewpoints"] = Viewpoints,
        ["refused"] = new JsonArray([.. Refused.Select(r => (JsonNode)new JsonObject { ["title"] = r.Title, ["reason"] = r.Reason })]),
    };
}

/// <summary>
/// The project's remarks (Lapin's BCF topics) sent to a Converge IFC project's BCF topics through its BCF 3.0 API, each topic, comment and
/// viewpoint under the GUID it has here, so that the server's BCF file (<see cref="ConvergeServer.IssuesFile"/>), read back by Lapin's
/// BCF import, finds the same remarks again. A topic's fields go when the remark was changed here after the server's last change (the
/// later edit wins); comments and viewpoints the server lacks are added, a comment's text edited here replaces the server's. Nothing is
/// deleted on either side.
/// </summary>
public static class ConvergeIssues
{
    /// <summary>The topic fields sent (BCF's writable ones Lapin keeps).</summary>
    static readonly string[] Fields = ["title", "description", "topic_type", "topic_status", "priority", "assigned_to", "due_date", "stage", "labels", "reference_links"];

    public static IssuesSent Send(ConvergeServer server, string projectId, IReadOnlyList<BcfTopic> topics, Action<string, int, int>? progress, CancellationToken ct)
    {
        var sent = new IssuesSent();
        var lists = Lists(server.Bcf(HttpMethod.Get, projectId, "/extensions", null, ct).Json as JsonObject);
        var n = 0;
        foreach (var t in topics)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke("Sending topics", n++, topics.Count);
            var path = $"/topics/{t.Guid:D}";
            var there = server.Bcf(HttpMethod.Get, projectId, path, null, ct);
            if (there.Status == HttpStatusCode.NotFound)
            {
                var body = FieldsOf(t, lists);
                body["guid"] = t.Guid.ToString("D");
                foreach (var f in Fields) if (body[f] == null) body.Remove(f);
                var made = server.Bcf(HttpMethod.Post, projectId, "/topics", body, ct);
                if (!made.Ok) { sent.Refused.Add((t.Title, Reason(made))); continue; }
                sent.Created++;
                SendParts(server, projectId, t, path, [], [], sent, ct);
                continue;
            }
            if (!there.Ok || there.Json is not JsonObject tj) { sent.Refused.Add((t.Title, Reason(there))); continue; }

            var fields = FieldsOf(t, lists);
            if (Same(fields, tj)) sent.Unchanged++;
            else if (Later(t.ModifiedDate ?? t.CreationDate, Str(tj, "modified_date") ?? Str(tj, "creation_date")))
            {
                // PUT replaces the writable fields: every one is sent, a cleared one as null.
                var put = server.Bcf(HttpMethod.Put, projectId, path, fields, ct);
                if (put.Ok) sent.Updated++; else { sent.Refused.Add((t.Title, Reason(put))); continue; }
            }
            else sent.NewerOnServer++;

            var vps = server.Bcf(HttpMethod.Get, projectId, $"{path}/viewpoints", null, ct);
            var cms = server.Bcf(HttpMethod.Get, projectId, $"{path}/comments", null, ct);
            var serverViewpoints = (vps.Json as JsonArray ?? []).OfType<JsonObject>().Select(v => Bcf.ParseGuid(Str(v, "guid"))).OfType<Guid>().ToHashSet();
            var serverComments = (cms.Json as JsonArray ?? []).OfType<JsonObject>()
                .Select(c => (Guid: Bcf.ParseGuid(Str(c, "guid")), Json: c)).Where(c => c.Guid != null).ToDictionary(c => c.Guid!.Value, c => c.Json);
            SendParts(server, projectId, t, path, serverViewpoints, serverComments, sent, ct);
        }
        progress?.Invoke("Sending topics", topics.Count, topics.Count);
        return sent;
    }

    /// <summary>The topic's viewpoints and comments the server lacks, added (viewpoints first: a comment may point at one); a comment edited here sent.</summary>
    static void SendParts(ConvergeServer server, string projectId, BcfTopic t, string path, HashSet<Guid> viewpoints, Dictionary<Guid, JsonObject> comments,
        IssuesSent sent, CancellationToken ct)
    {
        foreach (var v in t.Viewpoints.Where(v => !viewpoints.Contains(v.Guid)))
        {
            var r = server.Bcf(HttpMethod.Post, projectId, $"{path}/viewpoints", ViewpointOut(v), ct);
            if (r.Ok) { viewpoints.Add(v.Guid); sent.Viewpoints++; } else sent.Refused.Add((t.Title, Reason(r)));
        }
        foreach (var c in t.Comments.OrderBy(c => c.Date, StringComparer.Ordinal))
        {
            if (comments.TryGetValue(c.Guid, out var had))
            {
                if (Str(had, "comment") != c.Text && Later(c.ModifiedDate ?? c.Date, Str(had, "modified_date") ?? Str(had, "date")))
                {
                    var r = server.Bcf(HttpMethod.Put, projectId, $"{path}/comments/{c.Guid:D}", new JsonObject { ["comment"] = c.Text }, ct);
                    if (!r.Ok) sent.Refused.Add((t.Title, Reason(r)));
                }
                continue;
            }
            var body = new JsonObject { ["guid"] = c.Guid.ToString("D"), ["comment"] = c.Text };
            if (c.Date is { Length: > 0 }) body["date"] = c.Date;
            if (c.Viewpoint is { } vg && viewpoints.Contains(vg)) body["viewpoint_guid"] = vg.ToString("D");
            var made = server.Bcf(HttpMethod.Post, projectId, $"{path}/comments", body, ct);
            if (made.Ok) sent.Comments++; else sent.Refused.Add((t.Title, Reason(made)));
        }
    }

    static string Reason(ConvergeServer.BcfAnswer a) => a.Status switch
    {
        HttpStatusCode.Forbidden => a.Detail is { Length: > 0 } d ? d : "Your role in the project does not let you change BCF topics.",
        HttpStatusCode.NotFound => "The project's BCF topics are not there (are you in the project?).",
        _ => a.Detail is { Length: > 0 } d ? d : $"The server answered {(int)a.Status}.",
    };

    /// <summary>
    /// The project's lists of topic statuses, types and priorities (BCF leaves them to the project: its extensions), by field. Lapin's
    /// own are written the way the project writes them when they differ only in case ("In progress" goes as "In Progress").
    /// </summary>
    internal static Dictionary<string, string[]> Lists(JsonObject? extensions) =>
        new[] { "topic_status", "topic_type", "priority" }.ToDictionary(k => k,
            k => (extensions?[k] as JsonArray ?? []).Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : null).OfType<string>().ToArray());

    /// <summary><paramref name="value"/> as <paramref name="list"/> spells it, when it is there but for case; else as it is.</summary>
    internal static string? Spelled(string? value, IEnumerable<string> list) =>
        value == null ? null : list.FirstOrDefault(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase)) ?? value;

    /// <summary>
    /// The server's BCF file made ready for Lapin's import: its statuses, types and priorities spelled as Lapin's lists spell them (the
    /// server's "In Progress" read as Lapin's "In progress"); a value Lapin does not have ("ReOpened") is kept as it is.
    /// </summary>
    public static byte[] ForLapin(byte[] bcf)
    {
        var file = BcfReader.Read(bcf);
        var topics = file.Topics.Select(t => t with
        {
            Status = Spelled(t.Status, Remarks.Statuses), Type = Spelled(t.Type, Remarks.Types), Priority = Spelled(t.Priority, Remarks.Priorities),
        }).ToList();
        return BcfWriter.Write(file with { Topics = topics });
    }

    /// <summary>A remark's fields as BCF JSON (snake_case), its status, type and priority spelled as the project's lists; a field it lacks is null.</summary>
    internal static JsonObject FieldsOf(BcfTopic t, Dictionary<string, string[]>? lists = null) => new()
    {
        ["title"] = t.Title, ["description"] = Text(t.Description),
        ["topic_type"] = Spelled(Text(t.Type), lists?["topic_type"] ?? []), ["topic_status"] = Spelled(Text(t.Status), lists?["topic_status"] ?? []),
        ["priority"] = Spelled(Text(t.Priority), lists?["priority"] ?? []),
        ["assigned_to"] = Text(t.AssignedTo), ["due_date"] = Text(t.DueDate), ["stage"] = Text(t.Stage),
        ["labels"] = t.Labels.Count > 0 ? new JsonArray([.. t.Labels.Select(l => (JsonNode)l)]) : null,
        ["reference_links"] = t.Links.Count > 0 ? new JsonArray([.. t.Links.Select(l => (JsonNode)l)]) : null,
    };

    static string? Text(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    static string? Str(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>The remark's fields as the server has them: strings (empty as none, a date by its day), lists in order.</summary>
    internal static bool Same(JsonObject mine, JsonObject server)
    {
        foreach (var f in Fields)
        {
            if (f is "labels" or "reference_links")
            {
                var a = (mine[f] as JsonArray ?? []).Select(x => (string?)x).ToList();
                var b = (server[f] as JsonArray ?? []).Select(x => (string?)x).ToList();
                if (!a.SequenceEqual(b)) return false;
                continue;
            }
            var x = (string?)mine[f];
            var y = Str(server, f);
            if (f == "due_date") { x = Day(x); y = Day(y); }
            if ((x ?? "") != (y ?? "")) return false;
        }
        return true;
    }

    static string? Day(string? s) => s is { Length: >= 10 } ? s[..10] : s;

    /// <summary>Whether <paramref name="mine"/> is a later moment than <paramref name="theirs"/> (one not told counts as earliest).</summary>
    internal static bool Later(string? mine, string? theirs)
    {
        static DateTimeOffset? At(string? s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        var a = At(mine);
        var b = At(theirs);
        return a != null && (b == null || a > b);
    }

    static JsonObject Xyz(BcfPoint p) => new() { ["x"] = p.X, ["y"] = p.Y, ["z"] = p.Z };

    /// <summary>A viewpoint as BCF 3.0's API takes it (viewpoint_POST): its camera, lines, planes, components and snapshot.</summary>
    internal static JsonObject ViewpointOut(BcfViewpoint v)
    {
        var o = new JsonObject { ["guid"] = v.Guid.ToString("D") };
        if (v.Index is { } i) o["index"] = i;
        if (v.Camera is { } c)
        {
            var cam = new JsonObject
            {
                ["camera_view_point"] = Xyz(c.ViewPoint), ["camera_direction"] = Xyz(c.Direction), ["camera_up_vector"] = Xyz(c.Up), ["aspect_ratio"] = c.AspectRatio ?? 1.5,
            };
            if (c.Perspective) { cam["field_of_view"] = c.FieldOfView; o["perspective_camera"] = cam; }
            else { cam["view_to_world_scale"] = c.ViewToWorldScale; o["orthogonal_camera"] = cam; }
        }
        if (v.Lines.Count > 0) o["lines"] = new JsonArray([.. v.Lines.Select(l => (JsonNode)new JsonObject { ["start_point"] = Xyz(l.Start), ["end_point"] = Xyz(l.End) })]);
        if (v.ClippingPlanes.Count > 0) o["clipping_planes"] = new JsonArray([.. v.ClippingPlanes.Select(p => (JsonNode)new JsonObject { ["location"] = Xyz(p.Location), ["direction"] = Xyz(p.Direction) })]);
        o["components"] = new JsonObject
        {
            ["selection"] = new JsonArray([.. v.Selection.Select(s => (JsonNode)new JsonObject { ["ifc_guid"] = s })]),
            ["visibility"] = new JsonObject
            {
                ["default_visibility"] = v.DefaultVisibility,
                ["exceptions"] = new JsonArray([.. v.Exceptions.Select(s => (JsonNode)new JsonObject { ["ifc_guid"] = s })]),
            },
        };
        if (v.Snapshot is { Length: > 0 } png)
            o["snapshot"] = new JsonObject { ["snapshot_type"] = png.Length > 3 && png[0] == 0xFF && png[1] == 0xD8 ? "jpg" : "png", ["snapshot_data"] = Convert.ToBase64String(png) };
        return o;
    }
}
