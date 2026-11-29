using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using GlobalReminder;

internal static class McpVerification
{
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue };
    private static int checks;
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        checks++; Console.WriteLine("PASS " + message);
    }
    private static string Request(object id, string method, object parameters)
    { return Json.Serialize(new { jsonrpc = "2.0", id = id, method = method, @params = parameters }); }
    private static string Notification(string method, object parameters)
    { return Json.Serialize(new { jsonrpc = "2.0", method = method, @params = parameters }); }
    private static string Init()
    {
        return Request(0, "initialize", new { protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "isolated-verification", version = "1" } }) + "\n" +
            Notification("notifications/initialized", new { });
    }
    private static string Tool(int id, string name, object arguments)
    { return Request(id, "tools/call", new { name = name, arguments = arguments }); }
    private static Dictionary<string, object> Dict(object value) { return (Dictionary<string, object>)value; }
    private static Dictionary<string, object>[] Session(Store store, bool running, params string[] messages)
    {
        var output = new StringWriter(CultureInfo.InvariantCulture);
        Check(Mcp.Run(store, new StringReader(String.Join("\n", messages) + "\n"), output, () => running) == 0, "STDIO session reaches EOF cleanly");
        return output.ToString().Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => Dict(Json.DeserializeObject(line))).ToArray();
    }
    private static Dictionary<string, object> Payload(Dictionary<string, object> response)
    {
        var result = Dict(response["result"]);
        var first = Dict(((IEnumerable)result["content"]).Cast<object>().First());
        return Dict(Json.DeserializeObject((string)first["text"]));
    }
    private static bool ToolError(Dictionary<string, object> response) { return (bool)Dict(response["result"])["isError"]; }
    private static int ErrorCode(Dictionary<string, object> response) { return Convert.ToInt32(Dict(response["error"])["code"]); }

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            string directory = Path.GetFullPath(args[0]); Directory.CreateDirectory(directory);
            var store = new Store(Path.Combine(directory, "mcp-test-" + Guid.NewGuid().ToString("N") + ".json"));
            string due = DateTimeOffset.UtcNow.AddDays(2).ToString("yyyy-MM-dd'T'HH:mmzzz", CultureInfo.InvariantCulture);
            var call = new { request_id = "mcp-qa-request-1", text = "MCP isolated verification only", due = due };

            var responses = Session(store, false, Request(1, "tools/list", new { }));
            Check(ErrorCode(responses.Single()) == -32002, "tools rejected before initialize");
            responses = Session(store, false, Init(), Request(1, "tools/list", new { }));
            Check(responses.Length == 2, "initialized notification produces no response");
            var init = Dict(responses[0]["result"]);
            Check((string)init["protocolVersion"] == "2025-06-18" && Dict(init["capabilities"]).ContainsKey("tools"), "initialize negotiates version and tools capability");
            var descriptors = ((IEnumerable)Dict(responses[1]["result"])["tools"]).Cast<object>().Select(Dict).ToArray();
            Check(descriptors.Length == 5, "only five reminder tools exposed");
            Check(descriptors.All(d => (bool)Dict(d["inputSchema"])["additionalProperties"] == false), "argument schemas reject extra properties");
            Check((bool)Dict(descriptors.Single(d => (string)d["name"] == "reminder_create")["annotations"])["idempotentHint"], "create tool advertises request-key idempotency");

            responses = Session(store, false, Init(), Tool(1, "reminder_create", call));
            Check(ToolError(responses.Last()) && store.Access(d => d.Items.Count, false) == 0, "offline dispatcher cannot create reminder");
            responses = Session(store, true, Init(), Tool(1, "reminder_create", call));
            Check(ToolError(responses.Last()) && store.Access(d => d.Items.Count, false) == 0, "missing PushPlus setup cannot create reminder");

            store.SaveToken("qa-mcp-token-never-sent");
            responses = Session(store, true, Init(), Tool(1, "reminder_create", call), Tool(2, "reminder_create", call));
            Check(!ToolError(responses[1]) && !ToolError(responses[2]), "valid create and identical retry succeed");
            string id = (string)Dict(Payload(responses[1])["reminder"])["id"];
            Check(id == (string)Dict(Payload(responses[2])["reminder"])["id"] && store.Access(d => d.Items.Count, false) == 1,
                "retried creation has same ID and only one stored reminder");
            var concurrent = Enumerable.Range(0, 8).Select(index => Task.Run(() =>
            {
                var output = new StringWriter(CultureInfo.InvariantCulture);
                int result = Mcp.Run(store, new StringReader(Init() + "\n" + Tool(20 + index, "reminder_create", call) + "\n"), output, () => true);
                if (result != 0 || output.ToString().Contains("\"isError\":true")) throw new Exception("Concurrent create failed.");
            })).ToArray();
            Task.WaitAll(concurrent);
            Check(store.Access(d => d.Items.Count, false) == 1, "concurrent MCP sessions with one request ID create only one reminder");
            Check((string)Payload(responses[1])["channel"] == "PushPlus App", "success explicitly names PushPlus App channel");
            responses = Session(store, true, Init(), Tool(1, "reminder_create", new { request_id = call.request_id, text = "changed intent", due = due }));
            Check(ToolError(responses.Last()) && store.Access(d => d.Items.Count, false) == 1, "same request ID cannot silently create different reminder");

            responses = Session(store, true, Init(), Tool(1, "reminder_create", new { request_id = "missing-zone", text = "test", due = "2030-01-01T14:00" }));
            Check(ErrorCode(responses.Last()) == -32602, "date without explicit timezone rejected");
            responses = Session(store, true, Init(), Tool(1, "reminder_create", new { request_id = "injected-path", text = "test", due = due, path = "C:\\anything" }));
            Check(ErrorCode(responses.Last()) == -32602, "unexpected filesystem argument rejected");
            responses = Session(store, true, Init(), Tool(1, "run_shell", new { command = "echo invalid" }));
            Check(ErrorCode(responses.Last()) == -32602, "no arbitrary shell tool available");

            responses = Session(store, true, Init(), Tool(1, "reminder_update", new { id = id, text = "updated isolated reminder", due = due }),
                Tool(2, "reminder_list", new { status = "pending", limit = 1, offset = 0 }), Tool(3, "reminder_status", new { }));
            Check(!ToolError(responses[1]) && store.Access(d => d.Items.Single().Text, false) == "updated isolated reminder", "update uses existing store ID");
            Check(Convert.ToInt32(Payload(responses[2])["total"]) == 1, "list returns pending total with bounded pagination");
            Check((bool)Payload(responses[3])["running"] && (bool)Payload(responses[3])["configured"], "status reports dispatcher and configured state");
            string serialized = Json.Serialize(responses);
            Check(!serialized.Contains("qa-mcp-token-never-sent") && !serialized.Contains("ProtectedToken") && !serialized.Contains("RecoveryDirectory"), "tool responses do not expose token or local settings");

            responses = Session(store, true, Init(), Tool(1, "reminder_cancel", new { id = id }), Tool(2, "reminder_list", new { status = "history" }));
            Check(!ToolError(responses[1]) && store.Access(d => d.Items.Single().Status, false) == "已取消", "cancel targets single existing reminder");
            Check(Convert.ToInt32(Payload(responses[2])["total"]) == 1, "history filter returns cancelled reminder");

            int count = store.Access(d => d.Items.Count, false);
            responses = Session(store, true, Init(), Notification("tools/call", new { name = "reminder_create", arguments = new { request_id = "notification-must-not-create", text = "invalid", due = due } }),
                Notification("notifications/cancelled", new { requestId = 99, reason = "none" }), Request(4, "ping", new { }));
            Check(responses.Length == 2 && store.Access(d => d.Items.Count, false) == count, "notifications never mutate reminders or receive responses");

            responses = Session(store, true, "not json", "[]", Request(null, "ping", new { }), new string('x', 65537), Init(), Request(5, "ping", new { }));
            Check(responses.Length == 6 && ErrorCode(responses[0]) == -32700 && ErrorCode(responses[1]) == -32600 &&
                ErrorCode(responses[2]) == -32600 && ErrorCode(responses[3]) == -32700 && responses.Last().ContainsKey("result"), "malformed and oversized frames rejected; subsequent session remains usable");
            Console.WriteLine("MCP verification passed: " + checks + " checks. No network send or live configuration performed.");
            return 0;
        }
        catch (Exception error) { Console.WriteLine(error); return 1; }
    }
}
