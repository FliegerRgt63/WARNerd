using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class DeckCodecCli
{
    private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    public static int Main(string[] args)
    {
        try
        {
            if (args == null || args.Length == 0) throw CodecFailure.Invalid("COMMAND_INVALID");
            string command = args[0];
            Dictionary<string, List<string>> options = ParseOptions(args, 1);
            if (command == "decode") return DirectDecode(options);
            if (command == "encode") return DirectEncode(options);
            if (command == "bitstream-decode") return DirectBitstream(options);
            if (command == "screen") return DirectScreen(options);
            if (command == "rpc") return Rpc(options);
            throw CodecFailure.Invalid("COMMAND_INVALID");
        }
        catch (CodecFailure failure)
        {
            Console.Error.WriteLine(JsonOut.Error(failure));
            return ExitCode(failure.Code);
        }
        catch (Exception)
        {
            CodecFailure safe = CodecFailure.Policy("INTERNAL_FAIL_CLOSED");
            Console.Error.WriteLine(JsonOut.Error(safe));
            return 3;
        }
    }

    private static int ExitCode(string code)
    {
        if (code == DeckCodecConstants.TooLarge) return 5;
        if (code == DeckCodecConstants.Policy) return 3;
        return 2;
    }

    private static Dictionary<string, List<string>> ParseOptions(string[] args, int start)
    {
        Dictionary<string, List<string>> result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        for (int i = start; i < args.Length; i++)
        {
            string key = args[i];
            if (!key.StartsWith("--", StringComparison.Ordinal) || key.Length < 3)
                throw CodecFailure.Invalid("REQUEST_INVALID");
            if (i + 1 >= args.Length) throw CodecFailure.Invalid("REQUEST_INVALID");
            string value = args[++i];
            List<string> list;
            if (!result.TryGetValue(key.Substring(2), out list))
            {
                list = new List<string>();
                result[key.Substring(2)] = list;
            }
            list.Add(value);
        }
        return result;
    }

    private static string Option(Dictionary<string, List<string>> options, string name, bool required)
    {
        List<string> list;
        if (!options.TryGetValue(name, out list) || list.Count == 0)
        {
            if (required) throw CodecFailure.Invalid("REQUEST_INVALID");
            return null;
        }
        if (list.Count != 1) throw CodecFailure.Invalid("REQUEST_INVALID");
        return list[0];
    }

    private static string InputCode(Dictionary<string, List<string>> options)
    {
        string code = Option(options, "code", false);
        return code != null ? code : ReadStdinText();
    }

    private static string ReadStdinText()
    {
        try
        {
            using (Stream stdin = Console.OpenStandardInput())
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buffer = new byte[8192];
                int read;
                while ((read = stdin.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (ms.Length + read > 16 * 1024 * 1024)
                        throw CodecFailure.TooLarge("RAW_INPUT_TOO_LARGE");
                    ms.Write(buffer, 0, read);
                }
                return Utf8.GetString(ms.ToArray());
            }
        }
        catch (CodecFailure) { throw; }
        catch (Exception) { throw CodecFailure.Invalid("INPUT_NOT_STRING"); }
    }

    private static int DirectDecode(Dictionary<string, List<string>> options)
    {
        DeckCodecService service = DeckCodecService.Load(Option(options, "bundle", true));
        string code = InputCode(options);
        DeckDto dto = service.Decode(code);
        Console.Out.WriteLine(JsonOut.Ok(dto.ToJson()));
        return 0;
    }

    private static int DirectEncode(Dictionary<string, List<string>> options)
    {
        DeckCodecService service = DeckCodecService.Load(Option(options, "bundle", true));
        string text = Option(options, "dto", false);
        string path = Option(options, "dto-file", false);
        if (text == null && path == null) text = ReadStdinText();
        else if (path != null)
        {
            try { text = Utf8.GetString(File.ReadAllBytes(path)); }
            catch (Exception) { throw CodecFailure.Invalid("DTO_INVALID"); }
        }
        object node;
        try { node = JsonCodec.Parse(text); }
        catch (Exception) { throw CodecFailure.Invalid("DTO_INVALID"); }
        string code = service.Encode(node);
        Console.Out.WriteLine(JsonOut.Ok(JsonOut.Str(code)));
        return 0;
    }

    private static int DirectBitstream(Dictionary<string, List<string>> options)
    {
        string code = InputCode(options);
        BitDeck bits = StrictBitCodec.DecodeBitstream(code);
        Console.Out.WriteLine(JsonOut.Ok(BitDeckJson(bits)));
        return 0;
    }

    private static int DirectScreen(Dictionary<string, List<string>> options)
    {
        DeckCodecService service = DeckCodecService.Load(Option(options, "bundle", true));
        string input = Option(options, "input", true);
        string outPath = Option(options, "out", false);
        string reportPath = Option(options, "report", false);
        string sourceRef = Option(options, "source-ref", false);
        ScreenResult result = DeckScreener.Screen(service, input, sourceRef);
        if (!String.IsNullOrEmpty(outPath)) WriteText(outPath, result.CandidatesJson);
        if (!String.IsNullOrEmpty(reportPath)) WriteText(reportPath, result.ReportJson);
        Console.Out.WriteLine(JsonOut.Ok(result.ReportJson));
        return 0;
    }

    private static void WriteText(string path, string text)
    {
        try
        {
            string full = Path.GetFullPath(path);
            string parent = Path.GetDirectoryName(full);
            if (!String.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
            string temp = full + ".tmp." + System.Diagnostics.Process.GetCurrentProcess().Id;
            File.WriteAllText(temp, text + "\n", new UTF8Encoding(false));
            if (File.Exists(full)) File.Delete(full);
            File.Move(temp, full);
        }
        catch (Exception) { throw CodecFailure.Policy("OUTPUT_WRITE_FAILED"); }
    }

    private static int Rpc(Dictionary<string, List<string>> options)
    {
        DeckCodecService service = DeckCodecService.Load(Option(options, "bundle", true));
        string text = ReadStdinText();
        object parsed;
        try { parsed = JsonCodec.Parse(text); }
        catch (Exception)
        {
            Console.Out.WriteLine(JsonOut.Error(CodecFailure.Invalid("REQUEST_INVALID")));
            return 0;
        }
        List<object> list = parsed as List<object>;
        if (list != null)
        {
            List<string> responses = new List<string>();
            for (int i = 0; i < list.Count; i++) responses.Add(ProcessRpc(service, list[i]));
            Console.Out.WriteLine(JsonOut.Array(responses));
        }
        else Console.Out.WriteLine(ProcessRpc(service, parsed));
        return 0;
    }

    private static string ProcessRpc(DeckCodecService service, object node)
    {
        try
        {
            Dictionary<string, object> req = node as Dictionary<string, object>;
            if (req == null) throw CodecFailure.Invalid("REQUEST_INVALID");
            string op = req.ContainsKey("op") ? req["op"] as string : null;
            if (op == null) throw CodecFailure.Invalid("REQUEST_INVALID");
            object codeNode;
            if (op == "decode")
            {
                object code = null;
                if (req.TryGetValue("code", out codeNode)) code = codeNode;
                DeckDto dto = service.DecodeObject(code);
                return JsonOut.Ok(dto.ToJson());
            }
            if (op == "bitstreamDecode")
            {
                object code = null;
                if (req.TryGetValue("code", out codeNode)) code = codeNode;
                BitDeck bits = service.DecodeBitstreamObject(code);
                return JsonOut.Ok(BitDeckJson(bits));
            }
            if (op == "encode")
            {
                object dto = null;
                if (req.ContainsKey("dto")) dto = req["dto"];
                string code = service.Encode(dto);
                return JsonOut.Ok(JsonOut.Str(code));
            }
            if (op == "ping")
            {
                return JsonOut.Ok(JsonOut.Str("w106a-csharp-v1"));
            }
            throw CodecFailure.Invalid("REQUEST_INVALID");
        }
        catch (CodecFailure failure)
        {
            return JsonOut.Error(failure);
        }
        catch (Exception)
        {
            return JsonOut.Error(CodecFailure.Policy("INTERNAL_FAIL_CLOSED"));
        }
    }

    private static string BitDeckJson(BitDeck deck)
    {
        List<string> cards = new List<string>();
        for (int i = 0; i < deck.Cards.Count; i++)
        {
            BitCard c = deck.Cards[i];
            cards.Add(JsonOut.Obj(
                "vet", JsonOut.Num(c.Vet),
                "unitCode", JsonOut.Num(c.UnitCode),
                "transportCode", JsonOut.Num(c.TransportCode)));
        }
        return JsonOut.Obj(
            "codeVersion", JsonOut.Num(DeckCodecConstants.CodeVersion),
            "modded", "false",
            "divisionCode", JsonOut.Num(deck.DivisionCode),
            "numberCards", JsonOut.Num(deck.NumberCards),
            "xpBits", JsonOut.Num(deck.XpBits),
            "unitBits", JsonOut.Num(deck.UnitBits),
            "cards", JsonOut.Array(cards));
    }
}
