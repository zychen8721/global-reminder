using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace GlobalReminder
{
    // Local STDIO only. The host launches this process using the current Windows account.
    // No network listener, arbitrary commands, file paths or token-management tools are exposed.
    internal static class Mcp
    {
        private const string Version = "2025-06-18";
        private const int MaxMessage = 65536;

        internal static int Run(Store store, TextReader input, TextWriter output, Func<bool> dispatcherRunning)
        {
            bool initializeReplied = false, initialized = false;
            var json = new JavaScriptSerializer { MaxJsonLength = MaxMessage, RecursionLimit = 24 };
            try
            {
                string line;
                bool oversized;
                while ((line = ReadLine(input, out oversized)) != null)
                {
                    if (oversized) { Write(output, Error(null, -32700, "Message exceeds 65536 characters.")); continue; }
                    if (String.IsNullOrWhiteSpace(line)) continue;
                    Dictionary<string, object> request;
                    try { request = json.DeserializeObject(line) as Dictionary<string, object>; }
                    catch (Exception ex)
                    {
                        if (!(ex is ArgumentException) && !(ex is InvalidOperationException)) throw;
                        Write(output, Error(null, -32700, "Invalid JSON.")); continue;
                    }
                    object id = null, rawMethod, rawVersion;
                    bool hasId = request != null && request.TryGetValue("id", out id);
                    if (request == null || !request.TryGetValue("jsonrpc", out rawVersion) || !Equals(rawVersion, "2.0") ||
                        !request.TryGetValue("method", out rawMethod) || !(rawMethod is string) ||
                        (hasId && !ValidId(id)))
                    {
                        Write(output, Error(null, -32600, "Invalid JSON-RPC request.")); continue;
                    }
                    var method = (string)rawMethod;
                    if (!hasId)
                    {
                        if (method == "notifications/initialized" && initializeReplied) initialized = true;
                        // Never execute a tool call carried in a notification.
                        continue;
                    }
                    try
                    {
                        var parameters = Object(request, "params", false);
                        if (method == "initialize")
                        {
                            if (initializeReplied) throw new RpcError(-32600, "Already initialized.");
                            string requestedVersion = StringValue(parameters, "protocolVersion", 32);
                            Object(parameters, "capabilities", true);
                            var client = Object(parameters, "clientInfo", true);
                            StringValue(client, "name", 256); StringValue(client, "version", 256);
                            initializeReplied = true;
                            string version = new[] { Version, "2025-03-26", "2024-11-05" }.Contains(requestedVersion) ? requestedVersion : Version;
                            Write(output, Result(id, new
                            {
                                protocolVersion = version,
                                capabilities = new { tools = new { listChanged = false } },
                                serverInfo = new { name = "global-reminder", version = "2.4.6" },
                                instructions = "管理当前 Windows 电脑的全局提醒。只有工具返回 ok=true 才能说提醒已保存；答复必须包含准确时间、时区与 PushPlus App 渠道。先确认用户要求的时间，缺少日期或时区时不要猜测。create 的 request_id 对同一请求重试必须相同。电脑上的提醒程序须持续运行，MCP 进程本身不负责发送。"
                            }));
                        }
                        else if (method == "ping") Write(output, Result(id, new { }));
                        else if (!initialized) throw new RpcError(-32002, "Initialize and send notifications/initialized first.");
                        else if (method == "tools/list")
                        {
                            if (parameters.ContainsKey("cursor")) throw new RpcError(-32602, "No further tool pages.");
                            Write(output, Result(id, new { tools = Tools() }));
                        }
                        else if (method == "tools/call")
                        {
                            string name = StringValue(parameters, "name", 100);
                            var arguments = Object(parameters, "arguments", false);
                            object value;
                            try
                            {
                                value = Call(store, dispatcherRunning, name, arguments);
                                Write(output, Result(id, ToolResult(value, false)));
                            }
                            catch (RpcError) { throw; }
                            catch (Exception ex)
                            {
                                string message = ex is ArgumentException || ex is InvalidOperationException
                                    ? ex.Message : "提醒操作未确认完成。请读取提醒列表核对；创建重试请使用相同 request_id。";
                                Write(output, Result(id, ToolResult(new { ok = false, error = message, channel = "PushPlus App" }, true)));
                            }
                        }
                        else throw new RpcError(-32601, "Method not found.");
                    }
                    catch (RpcError ex) { Write(output, Error(id, ex.Code, ex.Message)); }
                    catch (Exception) { Write(output, Error(id, -32603, "Unable to process request.")); }
                }
                return 0;
            }
            catch (IOException) { return 1; }
            catch (ObjectDisposedException) { return 1; }
        }

        private static object Call(Store store, Func<bool> running, string name, Dictionary<string, object> args)
        {
            switch (name)
            {
                case "reminder_status":
                    CheckKeys(args);
                    bool isRunning = running();
                    return store.Access(data => new
                    {
                        ok = true, channel = "PushPlus App", running = isRunning,
                        configured = !String.IsNullOrEmpty(Store.ReadToken(data)),
                        pending_count = data.Items.Count(x => x.Status == "待发送"),
                        review_count = data.Items.Count(x => x.Status == "恢复待确认" || x.Status == "结果待确认"),
                        local_time = DateTimeOffset.Now.ToString("o"), time_zone_id = TimeZoneInfo.Local.Id
                    }, false);
                case "reminder_list":
                    CheckKeys(args, "status", "offset", "limit");
                    string status = args.ContainsKey("status") ? StringValue(args, "status", 16) : "all";
                    if (status != "all" && status != "pending" && status != "history") throw new RpcError(-32602, "status must be all, pending or history.");
                    int offset = Integer(args, "offset", 0, 0, Int32.MaxValue);
                    int limit = Integer(args, "limit", 50, 1, 100);
                    return store.Access(data =>
                    {
                        var matches = data.Items.Where(x => status == "all" || (status == "pending" ? IsPending(x) : !IsPending(x)))
                            .OrderBy(x => x.DueUtc).ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
                        return new { ok = true, channel = "PushPlus App", total = matches.Length, offset = offset,
                            next_offset = offset < matches.Length && matches.Length - offset > limit ? (int?)(offset + limit) : null,
                            items = matches.Skip(offset).Take(limit).Select(Item).ToArray() };
                    }, false);
                case "reminder_create":
                    CheckKeys(args, "request_id", "text", "due");
                    string requestId = StringValue(args, "request_id", 128);
                    if (!requestId.All(c => Char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.'))
                        throw new RpcError(-32602, "request_id must contain only letters, digits, hyphens, underscores or dots.");
                    string text = StringValue(args, "text", 500);
                    DateTime due = Due(args);
                    RequireSender(store, running);
                    var created = store.CreateOnce(requestId, text, due);
                    return new { ok = true, channel = "PushPlus App", reminder = Item(created), backup_warning = store.BackupError,
                        message = "提醒已记录；以返回的状态为准。待发送提醒由这台电脑后台经 PushPlus App 推送。" };
                case "reminder_update":
                    CheckKeys(args, "id", "text", "due");
                    string updateId = StringValue(args, "id", 128);
                    string updateText = StringValue(args, "text", 500);
                    DateTime updateDue = Due(args);
                    RequireSender(store, running);
                    var updated = store.Set(updateId, updateText, updateDue);
                    return new { ok = true, channel = "PushPlus App", reminder = Item(updated), backup_warning = store.BackupError };
                case "reminder_cancel":
                    CheckKeys(args, "id");
                    string cancelId = StringValue(args, "id", 128);
                    RequireSender(store, running);
                    store.Cancel(cancelId);
                    return new { ok = true, channel = "PushPlus App", id = cancelId, status = "已取消", backup_warning = store.BackupError };
                default: throw new RpcError(-32602, "Unknown tool.");
            }
        }

        private static bool IsPending(Reminder item) { return item.Status == "待发送" || item.Status == "恢复待确认"; }
        private static object Item(Reminder item)
        {
            return new { id = item.Id, text = item.Text, due = item.DueUtc.ToUniversalTime().ToString("o"),
                local_due = item.DueUtc.ToLocalTime().ToString("o"), status = item.Status, detail = item.Detail };
        }
        private static void RequireSender(Store store, Func<bool> running)
        {
            if (!running()) throw new InvalidOperationException("提醒未保存：请先启动全局提醒后台程序。");
            if (!store.Ready()) throw new InvalidOperationException("提醒未保存：请先在程序内配置 PushPlus 令牌。");
        }
        private static DateTime Due(Dictionary<string, object> args)
        {
            string value = StringValue(args, "due", 32);
            DateTimeOffset result;
            if (!DateTimeOffset.TryParseExact(value, "yyyy-MM-dd'T'HH:mmzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
                throw new RpcError(-32602, "due must include explicit date, time and UTC offset: yyyy-MM-ddTHH:mm+08:00.");
            return result.UtcDateTime;
        }
        private static object[] Tools()
        {
            return new[]
            {
                Tool("reminder_status", "查看提醒程序状态", "查看这台电脑后台是否运行、PushPlus 是否配置及时区。不返回任何令牌。", true, true,
                    new Dictionary<string, object>(), new string[0]),
                Tool("reminder_list", "查看提醒", "分页读取提醒内容、时间、状态。pending 包含恢复后待确认的提醒。", true, true,
                    new Dictionary<string, object> {
                        { "status", new { type = "string", @enum = new[] { "all", "pending", "history" } } },
                        { "offset", new { type = "integer", minimum = 0 } },
                        { "limit", new { type = "integer", minimum = 1, maximum = 100 } }
                    }, new string[0]),
                Tool("reminder_create", "添加 PushPlus 提醒", "按用户明确指定的内容和时间添加提醒。request_id 标识一次创建意图，重试必须复用同值；新提醒使用新值。返回成功才可确认已添加。", false, true,
                    new Dictionary<string, object> {
                        { "request_id", TextSchema("本次创建请求的稳定唯一标识；重试时保持不变。",128) },
                        { "text", TextSchema("用户要求到时提醒的内容。",500) },
                        { "due", DueSchema() }
                    }, new[] { "request_id", "text", "due" }),
                Tool("reminder_update", "修改提醒", "修改指定待发送或恢复待确认的提醒；先从列表取得其 id。必须由用户要求修改。", false, false,
                    new Dictionary<string, object> {
                        { "id", TextSchema("reminder_list 返回的提醒 id。",128) },
                        { "text", TextSchema("完整的新提醒内容。",500) },
                        { "due", DueSchema() }
                    }, new[] { "id", "text", "due" }),
                Tool("reminder_cancel", "取消提醒", "取消用户指定的待发送提醒。先从列表取得 id，不自动清空其他提醒。", false, false,
                    new Dictionary<string, object> { { "id", TextSchema("reminder_list 返回的提醒 id。",128) } }, new[] { "id" })
            };
        }
        private static object Tool(string name, string title, string description, bool readOnly, bool idempotent,
            Dictionary<string, object> properties, string[] required)
        {
            return new { name = name, title = title, description = description,
                inputSchema = new { type = "object", properties = properties, required = required, additionalProperties = false },
                annotations = new { title = title, readOnlyHint = readOnly, destructiveHint = !readOnly && name != "reminder_create",
                    idempotentHint = idempotent, openWorldHint = !readOnly } };
        }
        private static object TextSchema(string description, int max) { return new { type = "string", description = description, minLength = 1, maxLength = max }; }
        private static object DueSchema() { return new { type = "string", description = "明确日期、时间和UTC偏移，例如2026-11-15T14:00+08:00；不能省略时区。", pattern = "^\\d{4}-\\d{2}-\\d{2}T\\d{2}:\\d{2}[+-]\\d{2}:\\d{2}$" }; }
        private static void CheckKeys(Dictionary<string, object> value, params string[] allowed)
        {
            if (value.Keys.Any(key => !allowed.Contains(key))) throw new RpcError(-32602, "Unexpected tool argument.");
        }
        private static int Integer(Dictionary<string, object> values, string name, int fallback, int min, int max)
        {
            object value;
            if (!values.TryGetValue(name, out value)) return fallback;
            if (!(value is int) || (int)value < min || (int)value > max) throw new RpcError(-32602, "Invalid integer argument: " + name);
            return (int)value;
        }
        private static string StringValue(Dictionary<string, object> values, string name, int max)
        {
            object raw;
            string value = values.TryGetValue(name, out raw) ? raw as string : null;
            if (String.IsNullOrWhiteSpace(value) || value.Length > max) throw new RpcError(-32602, "Missing or invalid string: " + name);
            return value;
        }
        private static Dictionary<string, object> Object(Dictionary<string, object> value, string key, bool required)
        {
            object raw;
            if (!value.TryGetValue(key, out raw))
            {
                if (required) throw new RpcError(-32602, "Missing object: " + key);
                return new Dictionary<string, object>();
            }
            var result = raw as Dictionary<string, object>;
            if (result == null) throw new RpcError(-32602, "Invalid object: " + key);
            return result;
        }
        private static bool ValidId(object id) { return id is int || id is long || (id is string && ((string)id).Length <= 256); }
        private static object Result(object id, object result) { return new { jsonrpc = "2.0", id = id, result = result }; }
        private static object Error(object id, int code, string message) { return new { jsonrpc = "2.0", id = id, error = new { code = code, message = message } }; }
        private static object ToolResult(object result, bool error)
        {
            return new { content = new[] { new { type = "text", text = new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(result) } }, isError = error };
        }
        private static void Write(TextWriter output, object message)
        {
            output.WriteLine(new JavaScriptSerializer { MaxJsonLength = Int32.MaxValue }.Serialize(message));
            output.Flush();
        }
        private static string ReadLine(TextReader input, out bool oversized)
        {
            oversized = false;
            var buffer = new StringBuilder();
            int ch;
            bool any = false;
            while ((ch = input.Read()) >= 0)
            {
                any = true;
                if (ch == '\n') break;
                if (buffer.Length < MaxMessage) buffer.Append((char)ch);
                else oversized = true;
            }
            return any ? buffer.ToString().TrimEnd('\r') : null;
        }
        private sealed class RpcError : Exception
        {
            internal int Code;
            internal RpcError(int code, string message) : base(message) { Code = code; }
        }
    }
}
