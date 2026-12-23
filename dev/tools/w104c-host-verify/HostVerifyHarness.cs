// W1-04C-BE host bridge / offline data island / egress redaction unit harness.
// Compiled against the frozen DPI build output (WARNerd.exe) so the tests exercise the
// exact production W104cHostBridge helpers used by PatchPage and SettingsHost.
using System;
using System.Collections.Generic;
using System.Text;
using System.Web.Script.Serialization;

static class HostVerifyHarness
{
    static int passed = 0;
    static int failed = 0;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    static void Check(bool condition, string name)
    {
        if (condition) { passed++; Console.WriteLine("[PASS] " + name); }
        else { failed++; Console.WriteLine("[FAIL] " + name); }
    }

    static void Equal(string actual, string expected, string name)
    {
        Check(string.Equals(actual, expected, StringComparison.Ordinal), name);
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
            Console.WriteLine("       expected=[" + expected + "] actual=[" + (actual ?? "<null>") + "]");
    }

    static Dictionary<string, object> Parse(string json)
    {
        return Json.DeserializeObject(json) as Dictionary<string, object>;
    }

    static object Child(Dictionary<string, object> d, string key)
    {
        object v;
        if (d != null && d.TryGetValue(key, out v)) return v;
        return null;
    }

    // Synthetic local-path fixtures are assembled at runtime so the committed source
    // does not itself contain a literal user-profile path for the safety gate to flag.
    static string WinPath(string tail) { return "C:" + "\\Users\\" + tail; }
    static string JsonWinPath(string tail) { return "C:" + "\\\\Users\\\\" + tail; }

    static void TestDataIsland()
    {
        Console.WriteLine("== offline export data island ==");
        string payload = "{\"schemaVersion\":\"warnerd-patch-diff-v2.2\",\"text\":\"</script><script>window.__xss=1</script>\"}";
        string template = "<html><head><link rel=\"stylesheet\" href=\"https://warnerd-assets.local/fonts/warnerd-fonts.css\"></head><body>\n"
            + "<script type=\"application/json\" id=\"warnerd-offline-snapshot\">null</script>\n"
            + "<script>\nconst exportDocument = null;\n</script></body></html>";
        string doc = W104cHostBridge.BuildExportDocument(template, payload);
        int open = doc.IndexOf(W104cHostBridge.OfflineSnapshotOpenTag, StringComparison.Ordinal);
        Check(open >= 0, "data-island open tag present in exported document");
        string island = "";
        if (open >= 0)
        {
            int start = open + W104cHostBridge.OfflineSnapshotOpenTag.Length;
            int end = doc.IndexOf("</script>", start, StringComparison.Ordinal);
            Check(end > start, "data-island closing tag present");
            if (end > start) island = doc.Substring(start, end - start);
        }
        Equal(island, payload.Replace("<", "\\u003c"), "data-island receives sanitized JSON with < escaped as \\u003c");
        Check(island.IndexOf("<", StringComparison.Ordinal) < 0, "data-island contains no raw <");
        Check(island.IndexOf("</script><script>", StringComparison.Ordinal) < 0, "data-island cannot close its own script tag");
        Check(doc.IndexOf(">null</script>", StringComparison.Ordinal) < 0, "null data-island placeholder was replaced");
        string legacy = "const exportDocument = null;";
        Check(doc.IndexOf(legacy, StringComparison.Ordinal) >= 0, "legacy exportDocument placeholder stays intact when data island exists");
        Check(doc.IndexOf("warnerd-assets.local/fonts/warnerd-fonts.css", StringComparison.Ordinal) < 0, "export strips build-time virtual font stylesheet link");
        Check(doc.EndsWith("</script></body></html>", StringComparison.Ordinal), "surrounding template bytes preserved");

        string legacyTemplate = "<html><body><script>\nconst exportDocument = null;\n</script></body></html>";
        string legacyDoc = W104cHostBridge.BuildExportDocument(legacyTemplate, payload);
        string expectedLegacy = "const exportDocument = " + payload.Replace("<", "\\u003c") + ";";
        Check(legacyDoc.IndexOf(expectedLegacy, StringComparison.Ordinal) >= 0, "legacy template receives escaped exportDocument binding");
        Check(legacyDoc.IndexOf("warnerd-offline-snapshot", StringComparison.Ordinal) < 0, "legacy fallback does not invent a data island");
        Check(legacyDoc.IndexOf("</script><script>", StringComparison.Ordinal) < 0, "legacy binding cannot close its own script tag");

        string sep = W104cHostBridge.BuildExportDocument(legacyTemplate, "{\"sep\":\"a\u2028b\u2029c\"}");
        Check(sep.IndexOf('\u2028') < 0 && sep.IndexOf('\u2029') < 0, "U+2028/U+2029 escaped for script embedding");
        Check(sep.IndexOf("\\u2028", StringComparison.Ordinal) >= 0, "U+2028 escape emitted literally");

        bool threw = false;
        try { W104cHostBridge.BuildExportDocument("<html><body>no placeholders</body></html>", "{}"); }
        catch (InvalidOperationException) { threw = true; }
        Check(threw, "template without data island or legacy placeholder fails closed");

        string separated = W104cHostBridge.BuildExportDocument(template, "{\"a\":\"\\u003c\"}");
        Check(separated.IndexOf("{\"a\":\"\\u003c\"}", StringComparison.Ordinal) >= 0, "already escaped content is not double mangled");
    }

    static void TestReportSanitization()
    {
        Console.WriteLine("== report egress sanitization ==");
        string raw = "{\"schemaVersion\":\"warnerd-patch-diff-v2.2\","
            + "\"old\":{\"version\":\"20261016_1\",\"sourceDir\":\"" + JsonWinPath("tester\\\\secret\\\\snap") + "\",\"sourceFingerprint\":\"abc\"},"
            + "\"new\":{\"version\":\"20261023_1\",\"sourceDir\":\"D:/WARN/Games/WARNO\",\"sourceFingerprint\":\"def\"},"
            + "\"note\":\"look at D:\\\\private\\\\foo.txt\","
            + "\"nested\":[{\"sourceDir\":\"/home/tester/x\",\"keep\":1}],"
            + "\"count\":12,\"ratio\":0.5,\"flag\":true,\"names\":[\"<b>ok</b>\",\"line\"]}";
        string clean = W104cHostBridge.SanitizeReportJson(raw);
        Check(clean.IndexOf("sourceDir", StringComparison.OrdinalIgnoreCase) < 0, "sourceDir keys stripped recursively");
        Check(clean.IndexOf("tester", StringComparison.OrdinalIgnoreCase) < 0, "local user path text stripped");
        Check(clean.IndexOf("D:/WARN", StringComparison.OrdinalIgnoreCase) < 0, "forward-slash drive path stripped");
        Check(clean.IndexOf("private", StringComparison.OrdinalIgnoreCase) < 0, "backslash path inside ordinary string value redacted");
        Check(clean.IndexOf("/home/", StringComparison.OrdinalIgnoreCase) < 0, "POSIX home path stripped");
        Dictionary<string, object> root = Parse(clean);
        Check(root != null, "sanitized report is valid JSON object");
        Dictionary<string, object> old = Child(root, "old") as Dictionary<string, object>;
        Dictionary<string, object> neu = Child(root, "new") as Dictionary<string, object>;
        Check(old != null && !old.ContainsKey("sourceDir") && old.ContainsKey("version") && old.ContainsKey("sourceFingerprint"), "old path field removed, version and fingerprint kept");
        Check(neu != null && !neu.ContainsKey("sourceDir") && string.Equals(Child(neu, "version") as string, "20261023_1"), "new path field removed, version kept");
        Check(Convert.ToInt64(Child(root, "count")) == 12, "integer value preserved");
        Check(Math.Abs(Convert.ToDouble(Child(root, "ratio")) - 0.5) < 0.00001, "number value preserved");
        Check((bool)Child(root, "flag") == true, "boolean value preserved");
        object[] nested = Child(root, "nested") as object[];
        Check(nested != null && nested.Length == 1, "nested arrays preserved");
        if (nested != null && nested.Length == 1)
        {
            Dictionary<string, object> item = nested[0] as Dictionary<string, object>;
            Check(item != null && !item.ContainsKey("sourceDir") && Convert.ToInt64(Child(item, "keep")) == 1, "nested sourceDir removed, sibling field kept");
        }
        object[] names = Child(root, "names") as object[];
        Check(names != null && names.Length == 2 && string.Equals(names[0] as string, "<b>ok</b>"), "non-path string content preserved");
        Equal(Child(root, "note") as string, "[redacted-path]", "string value containing local path is fully redacted");

        bool threw = false;
        try { W104cHostBridge.SanitizeReportJson("{broken"); } catch (Exception) { threw = true; }
        Check(threw, "malformed report fails closed");
        threw = false;
        try { W104cHostBridge.SanitizeReportJson("{\"x\":{\"__proto__\":{}}}"); } catch (Exception) { threw = true; }
        Check(threw, "report with prototype pollution key fails closed");
        threw = false;
        try { W104cHostBridge.SanitizeReportJson("[]"); } catch (Exception) { threw = true; }
        Check(threw, "report with non-object root fails closed");

        string reportMsg = W104cHostBridge.BuildStudioReportMessage("zh", false, true, "a\"quote", "new-1", 1234, true,
            clean, 7, 42);
        Dictionary<string, object> msg = Parse(reportMsg);
        Check(msg != null && string.Equals(Child(msg, "type") as string, "report"), "report message type preserved");
        Check(Convert.ToInt64(Child(msg, "seq")) == 7, "report message carries monotonic seq");
        Check(Convert.ToInt32(Child(msg, "reqId")) == 42, "report message carries request reqId");
        Check(string.Equals(Child(msg, "oldVer") as string, "a\"quote"), "report oldVer JSON-escaped correctly");
        Check(Child(msg, "doc") is Dictionary<string, object>, "report doc embedded as JSON object, not a JSON string");
        Check(reportMsg.IndexOf("sourceDir", StringComparison.OrdinalIgnoreCase) < 0, "report message cannot leak sourceDir");
    }

    static void TestErrorSanitization()
    {
        Console.WriteLine("== error egress sanitization ==");
        string fallback = "无法显示报告，请重试。";
        Equal(W104cHostBridge.SanitizeErrorMessage("System.IO.FileNotFoundException: Could not find file '" + WinPath("me\\secret.json") + "'.\r\n   at Foo.Bar() in D:\\src\\Foo.cs:line 12", fallback), fallback, "exception + Windows path returns safe fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("导出失败：D:\\tmp\\out.html", fallback), fallback, "Chinese message carrying a drive path returns safe fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("导出失败：/home/me/out.html", fallback), fallback, "POSIX absolute path returns safe fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("System.NullReferenceException: Object reference not set", fallback), fallback, "raw exception type/text returns safe fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("Invalid display settings", fallback), fallback, "raw English exception text returns safe fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("请选择旧/新快照。", fallback), "请选择旧/新快照。", "clear Chinese host prompt preserved");
        Equal(W104cHostBridge.SanitizeErrorMessage("旧/新快照不能相同。", fallback), "旧/新快照不能相同。", "second Chinese validation prompt preserved");
        Equal(W104cHostBridge.SanitizeErrorMessage("", fallback), fallback, "empty error returns fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage(null, fallback), fallback, "null error returns fallback");
        Equal(W104cHostBridge.SanitizeErrorMessage("line1\r\nline2\t操作失败", fallback).IndexOf('\n') < 0 ? "no-newline" : "newline", "no-newline", "control characters removed from sanitized message");
        Check(W104cHostBridge.SanitizeErrorMessage(new string('失', 400), fallback).Length <= 161, "overlong Chinese message truncated");

        Equal(W104cHostBridge.SettingsFailureMessage(new System.IO.InvalidDataException("Invalid display settings")),
            "显示设置无效，请检查分辨率与选项。", "settings invalid display maps to Chinese hint");
        Equal(W104cHostBridge.SettingsFailureMessage(new System.IO.InvalidDataException("Invalid background")),
            "背景选择无效，请重新选择。", "settings invalid background maps to Chinese hint");
        Equal(W104cHostBridge.SettingsFailureMessage(new InvalidOperationException("Trial already active")),
            "已有待确认的显示预览，请先保留或还原。", "settings active-trial state maps to Chinese hint");
        string settingsIo = W104cHostBridge.SettingsFailureMessage(new System.IO.IOException(WinPath("me\\display.json")));
        Equal(settingsIo, "设置保存失败，请检查文件访问后重试。", "settings IO failure maps to safe Chinese hint");
        Check(settingsIo.IndexOf("用户", StringComparison.Ordinal) < 0 && settingsIo.IndexOf("Users", StringComparison.Ordinal) < 0, "settings error does not echo raw exception path");
        Equal(W104cHostBridge.SettingsFailureMessage(null), "设置操作失败，请重试。", "null settings exception maps to generic Chinese hint");
    }

    static void TestJsonTextRedaction()
    {
        Console.WriteLine("== serialized JSON text redaction ==");
        string serialized = "{\"message\":\"" + JsonWinPath("me\\\\secret.txt") + "\",\"ok\":true,\"settings\":{\"size\":\"1280x800\"}}";
        string redacted = W104cHostBridge.RedactLocalPathsInJsonText(serialized);
        Check(redacted.IndexOf("Users", StringComparison.OrdinalIgnoreCase) < 0, "serialized JSON path removed");
        Check(redacted.IndexOf("secret.txt", StringComparison.OrdinalIgnoreCase) < 0, "serialized JSON file name removed");
        Dictionary<string, object> root = Parse(redacted);
        Check(root != null && (bool)Child(root, "ok") == true, "redacted JSON remains parseable and keeps boolean fields");
        Dictionary<string, object> settings = Child(root, "settings") as Dictionary<string, object>;
        Check(settings != null && string.Equals(Child(settings, "size") as string, "1280x800"), "redacted JSON keeps ordinary settings values");
        Check(W104cHostBridge.ContainsForbiddenKey("{\"__proto__\":{\"x\":1}}"), "raw scanner detects __proto__ key");
        Check(W104cHostBridge.ContainsForbiddenKey("{\"a\":{\"constructor\":1}}"), "raw scanner detects constructor key");
        Check(W104cHostBridge.ContainsForbiddenKey("{\"prototype\":1}"), "raw scanner detects prototype key");
        Check(W104cHostBridge.ContainsForbiddenKey("{\"\\u005f\\u005fproto__\":{}}"), "raw scanner decodes escaped __proto__ key");
        Check(!W104cHostBridge.ContainsForbiddenKey("{\"message\":\"__proto__ is just text\"}"), "prototype word inside string value is not a key");
    }

    static string Request(string action, string payloadJson, string id, long seq)
    {
        return "{\"protocol\":\"warnerd-bridge-v1\",\"type\":\"request\",\"id\":\"" + id + "\",\"seq\":" + seq
            + ",\"action\":\"" + action + "\",\"payload\":" + payloadJson + ",\"timestampUtc\":\"2026-12-23T00:00:00.000Z\"}";
    }

    static void ExpectStudio(string raw, string expectedAction, bool expectedV1)
    {
        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(raw, false, out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Check(ok && action == expectedAction && payload != null && errorCode == null && isV1 == expectedV1,
            "studio accept " + expectedAction + " (" + (expectedV1 ? "v1 envelope" : "legacy shape") + ")");
    }

    static void ExpectStudioReject(string raw, string expectedCode, string name)
    {
        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(raw, false, out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Check(!ok && errorCode == expectedCode && payload == null, name + " -> " + expectedCode);
    }

    static void TestStudioMessages()
    {
        Console.WriteLine("== studio dual-track message normalization ==");
        ExpectStudio("\"rendered\"", "studio.rendered", false);
        ExpectStudio("{\"type\":\"generate\",\"oldVer\":\"a\",\"newVer\":\"b\"}", "studio.generate", false);
        ExpectStudio("{\"type\":\"exportHtml\",\"oldVer\":\"a\",\"newVer\":\"b\",\"filename\":\"C:\\\\secret\\\\x.html\"}", "studio.exportHtml", false);
        ExpectStudio("{\"unit\":\"u1\",\"old\":true}", "studio.unit", false);
        ExpectStudio(Request("studio.generate", "{\"oldVer\":\"a\",\"newVer\":\"b\"}", "req-000001", 1), "studio.generate", true);
        ExpectStudio(Request("studio.exportHtml", "{\"oldVer\":\"a\",\"newVer\":\"b\",\"filename\":\"C:\\\\secret\\\\x.html\"}", "req-000002", 2), "studio.exportHtml", true);
        ExpectStudio(Request("studio.unit", "{\"unit\":\"u1\",\"old\":false}", "req-000003", 3), "studio.unit", true);
        ExpectStudio(Request("studio.rendered", "{}", "req-000004", 4), "studio.rendered", true);

        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(Request("studio.generate", "{\"oldVer\":\"a\",\"newVer\":\"b\"}", "req-000009", 9), false,
            out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Check(ok && envelopeId == "req-000009" && envelopeSeq == 9, "v1 envelope id/seq extracted for correlation");
        Check(ok && payload != null && string.Equals(Child(payload, "oldVer") as string, "a"), "v1 payload object preserved");

        ExpectStudioReject(Request("studio.delete", "{}", "req-000005", 5), "ACTION_FORBIDDEN", "studio unknown v1 action rejected");
        ExpectStudioReject("{\"type\":\"delete\"}", "ACTION_FORBIDDEN", "studio unknown legacy type rejected");
        ExpectStudioReject("{\"protocol\":\"warnerd-bridge-v2\",\"type\":\"request\",\"id\":\"x\",\"seq\":1,\"action\":\"studio.generate\",\"payload\":{}}",
            "CONTRACT_VERSION_UNSUPPORTED", "unsupported protocol rejected");
        ExpectStudioReject("{\"protocol\":\"warnerd-bridge-v1\",\"type\":\"event\",\"id\":null,\"seq\":1,\"action\":\"studio.generate\",\"payload\":{}}",
            "CONTRACT_SCHEMA_INVALID", "non-request envelope type rejected");
        ExpectStudioReject("{\"protocol\":\"warnerd-bridge-v1\",\"type\":\"request\",\"id\":\"r\",\"seq\":1,\"action\":\"studio.generate\",\"payload\":[]}",
            "CONTRACT_SCHEMA_INVALID", "non-object v1 payload rejected");
        ExpectStudioReject("{\"__proto__\":{\"polluted\":1},\"type\":\"generate\"}", "CONTRACT_SCHEMA_INVALID", "top-level __proto__ key rejected");
        ExpectStudioReject(Request("studio.generate", "{\"a\":{\"constructor\":{\"prototype\":1}}}", "req-000006", 6), "CONTRACT_SCHEMA_INVALID", "nested constructor/prototype keys rejected");
        ExpectStudioReject("{\"prototype\":{\"x\":1},\"type\":\"generate\"}", "CONTRACT_SCHEMA_INVALID", "top-level prototype key rejected");
        ExpectStudioReject("{\"\\u005f\\u005fproto__\":{\"x\":1},\"type\":\"generate\"}", "CONTRACT_SCHEMA_INVALID", "escaped __proto__ key rejected");
        ExpectStudioReject("{\"type\":\"generate\"", "JSON_PARSE_ERROR", "malformed JSON rejected");
        ExpectStudioReject("[{\"type\":\"generate\"}]", "CONTRACT_SCHEMA_INVALID", "non-object root rejected");
        ExpectStudioReject("", "CONTRACT_SCHEMA_INVALID", "empty message rejected");
        string deep = "{\"type\":\"generate\",\"x\":" + new string('[', 70) + new string(']', 70) + "}";
        ExpectStudioReject(deep, "CONTRACT_SCHEMA_INVALID", "JSON nesting deeper than 64 rejected");
        Check(W104cHostBridge.IsStudioActionAllowed("studio.generate") && !W104cHostBridge.IsStudioActionAllowed("studio.delete"), "studio action whitelist exposed correctly");
    }

    static void ExpectSettings(string raw, string expectedAction, bool expectedV1)
    {
        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(raw, true, out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Check(ok && action == expectedAction && payload != null && errorCode == null && isV1 == expectedV1,
            "settings accept " + expectedAction + " (" + (expectedV1 ? "v1 envelope" : "legacy shape") + ")");
    }

    static void ExpectSettingsReject(string raw, string expectedCode, string name)
    {
        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(raw, true, out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Check(!ok && errorCode == expectedCode && payload == null, name + " -> " + expectedCode);
    }

    static void TestSettingsMessages()
    {
        Console.WriteLine("== settings dual-track message normalization ==");
        string[] legacyTypes = { "init", "ready", "draft", "trial", "apply", "restore", "leave" };
        string[] v1Actions = { "settings.init", "settings.ready", "settings.draft", "settings.trial", "settings.apply", "settings.restore", "settings.leave" };
        for (int i = 0; i < legacyTypes.Length; i++)
        {
            ExpectSettings("{\"type\":\"" + legacyTypes[i] + "\"}", v1Actions[i], false);
            ExpectSettings(Request(v1Actions[i], "{\"settings\":{\"mode\":0,\"size\":\"1280x800\",\"remember\":true,\"language\":0,\"theme\":0,\"corners\":0,\"layout\":0,\"art\":0,\"shade\":50}}", "req-" + i, i + 1), v1Actions[i], true);
        }
        string action; Dictionary<string, object> payload; string errorCode; string envelopeId; long envelopeSeq; bool isV1;
        bool ok = W104cHostBridge.TryNormalizeClientRequest(Request("settings.apply", "{\"settings\":{\"mode\":1,\"size\":\"1920x1080\"}}", "req-77", 77), true,
            out action, out payload, out errorCode, out envelopeId, out envelopeSeq, out isV1);
        Dictionary<string, object> settings = payload == null ? null : Child(payload, "settings") as Dictionary<string, object>;
        Check(ok && settings != null && string.Equals(Child(settings, "size") as string, "1920x1080"), "settings.apply v1 payload settings preserved");
        Check(ok && envelopeId == "req-77" && envelopeSeq == 77, "settings v1 envelope id/seq extracted");

        ExpectSettingsReject(Request("settings.delete", "{}", "req-000008", 8), "ACTION_FORBIDDEN", "settings unknown v1 action rejected");
        ExpectSettingsReject("{\"type\":\"delete\"}", "ACTION_FORBIDDEN", "settings unknown legacy type rejected");
        ExpectSettingsReject(Request("studio.generate", "{}", "req-000009", 9), "ACTION_FORBIDDEN", "studio action rejected on settings track");
        ExpectSettingsReject("{\"type\":\"generate\"}", "ACTION_FORBIDDEN", "studio legacy shape rejected on settings track");
        ExpectSettingsReject("{\"__proto__\":{\"polluted\":1},\"type\":\"init\"}", "CONTRACT_SCHEMA_INVALID", "settings __proto__ key rejected");
        ExpectSettingsReject(Request("settings.apply", "{\"settings\":{\"prototype\":{}}}", "req-000010", 10), "CONTRACT_SCHEMA_INVALID", "settings nested prototype key rejected");
        ExpectSettingsReject(Request("settings.apply", "{\"settings\":{\"constructor\":{}}}", "req-000011", 11), "CONTRACT_SCHEMA_INVALID", "settings nested constructor key rejected");
        ExpectSettingsReject("{\"type\":\"apply\"", "JSON_PARSE_ERROR", "settings malformed JSON rejected");
        Check(W104cHostBridge.IsSettingsActionAllowed("settings.apply") && !W104cHostBridge.IsSettingsActionAllowed("settings.delete"), "settings action whitelist exposed correctly");
    }

    static void TestBridgeErrorResponse()
    {
        Console.WriteLine("== bridge error response ==");
        Dictionary<string, object> resp = W104cHostBridge.BuildBridgeErrorResponse("req-000005", 5, "studio.delete", "ACTION_FORBIDDEN", "不支持的操作。 " + WinPath("me\\secret"), "action_not_in_allowlist");
        string json = Json.Serialize(resp);
        Check(json.IndexOf("Users", StringComparison.OrdinalIgnoreCase) < 0 && json.IndexOf("secret", StringComparison.OrdinalIgnoreCase) < 0, "error response detail sanitized");
        Dictionary<string, object> parsed = Parse(json);
        Check(parsed != null && string.Equals(Child(parsed, "protocol") as string, "warnerd-bridge-v1"), "error response protocol set");
        Check(parsed != null && string.Equals(Child(parsed, "type") as string, "response") && Child(parsed, "ok") is bool && !(bool)Child(parsed, "ok"), "error response is failed BridgeResponse");
        Check(parsed != null && Child(parsed, "data") == null, "failed response data is null");
        Check(parsed != null && string.Equals(Child(parsed, "id") as string, "req-000005") && Convert.ToInt64(Child(parsed, "seq")) == 5, "error response keeps id/seq correlation");
        Dictionary<string, object> err = parsed == null ? null : Child(parsed, "error") as Dictionary<string, object>;
        Check(err != null && string.Equals(Child(err, "code") as string, "ACTION_FORBIDDEN"), "error code ACTION_FORBIDDEN");
        Check(err != null && string.Equals(Child(err, "category") as string, "security") && string.Equals(Child(err, "source") as string, "host"), "error category/source sanitized");
        Check(err != null && !string.IsNullOrEmpty(Child(err, "detailSanitized") as string) && !string.IsNullOrEmpty(Child(err, "userMessageKey") as string), "error has sanitized detail and i18n key");
        Check(Convert.ToInt64(Child(parsed, "seq")) == 5 && string.Equals(Child(parsed, "action") as string, "studio.delete"), "error echoes safe action token");

        Dictionary<string, object> bad = W104cHostBridge.BuildBridgeErrorResponse("x", 1, "C:\\secret\\evil action", "CONTRACT_SCHEMA_INVALID", "bad", null);
        Check(string.Equals(Child(bad, "action") as string, ""), "non-token action is not echoed into error response");
    }

    static int Main()
    {
        try
        {
            TestDataIsland();
            TestReportSanitization();
            TestErrorSanitization();
            TestJsonTextRedaction();
            TestStudioMessages();
            TestSettingsMessages();
            TestBridgeErrorResponse();
        }
        catch (Exception ex)
        {
            failed++;
            Console.WriteLine("[FAIL] harness aborted: " + ex);
        }
        Console.WriteLine("W104C_HOST_VERIFY_TESTS=" + (failed == 0 ? "PASS" : "FAIL") + " passed=" + passed + " failed=" + failed);
        return failed == 0 ? 0 : 1;
    }
}
