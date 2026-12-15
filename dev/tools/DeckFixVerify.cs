using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

class DeckFixVerify
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic;
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    static void Field(object obj, string name, int value) { obj.GetType().GetField(name).SetValue(obj, value); }

    static void CheckSnapshotDelete()
    {
        FieldInfo cache = typeof(SnapshotStore).Assembly.GetType("AppState").GetField("CacheDir");
        string previous = (string)cache.GetValue(null);
        string dir = Path.Combine(Application.StartupPath, "source-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        cache.SetValue(null, dir);
        try
        {
            string target = Path.Combine(dir, "target.json"), source = Path.Combine(dir, "_sources.json");
            string valid = "{\"target\":{\"dir\":\"a\"},\"other\":{\"dir\":\"b\",\"extra\":{\"value\":7}}}";
            File.WriteAllText(target, "snapshot"); File.WriteAllText(source, valid, new UTF8Encoding(false));
            bool result;
            using (FileStream held = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                result = SnapshotStore.Delete("target");
            Require(!result && File.ReadAllText(target) == "snapshot" && File.ReadAllText(source) == valid,
                "locked source did not preserve snapshot and source");
            Require(!string.IsNullOrEmpty(SnapshotStore.LastError), "locked source did not report error");
            Require(Directory.GetFiles(dir, "*.deleting-*").Length == 0, "locked source left snapshot in temporary location");

            using (FileStream held = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                result = SnapshotStore.Delete("target");
            Require(!result && File.ReadAllText(target) == "snapshot" && File.ReadAllText(source) == valid,
                "source replacement failure did not preserve snapshot and source");
            Require(Directory.GetFiles(dir, "*.deleting-*").Length == 0, "source replacement failure left snapshot in temporary location");

            using (FileStream held = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read))
                result = SnapshotStore.Delete("target");
            Require(!result && File.ReadAllText(target) == "snapshot" && File.ReadAllText(source) == valid,
                "locked snapshot did not preserve both files");

            const string invalid = "{not valid json";
            File.WriteAllText(source, invalid, new UTF8Encoding(false));
            Require(!SnapshotStore.Delete("target") && File.ReadAllText(target) == "snapshot" && File.ReadAllText(source) == invalid,
                "malformed source did not preserve both files");

            File.WriteAllText(source, valid, new UTF8Encoding(false));
            Require(SnapshotStore.Delete("target") && !File.Exists(target), "valid deletion failed");
            var map = (Dictionary<string, object>)new JavaScriptSerializer().DeserializeObject(File.ReadAllText(source));
            Require(!map.ContainsKey("target") && map.ContainsKey("other") && ((Dictionary<string, object>)map["other"]).ContainsKey("extra"),
                "deletion damaged another source record or its extra fields");

            File.Delete(source); File.WriteAllText(target, "snapshot");
            Require(SnapshotStore.Delete("target") && !File.Exists(target), "missing source prevented deletion");
        }
        finally { cache.SetValue(null, previous); }
    }

    static void CheckPoolClipping()
    {
        Type colsType = typeof(DeckPage).GetNestedType("Cols", BindingFlags.NonPublic);
        object c = Activator.CreateInstance(colsType, true);
        Field(c, "Name", 40); Field(c, "NameW", 150); Field(c, "Card", 190); Field(c, "CardW", 50);
        Field(c, "Qty", 240); Field(c, "QtyW", 40); Field(c, "Vet", 280); Field(c, "VetW", 108);
        Field(c, "Trans", 390); Field(c, "TransW", 140); Field(c, "Price", 530); Field(c, "PriceW", 70); Field(c, "Tail", 610);
        MethodInfo draw = typeof(DeckPage).GetMethod("DrawRow", Private);
        foreach (int y in new int[] { 30, 43 })
        using (Bitmap bmp = new Bitmap(700, 100))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            Rectangle clip = new Rectangle(0, 40, 700, 12);
            g.SetClip(clip);
            draw.Invoke(null, new object[] { g, c, y, 40, "unit", "2/3", 6, new bool[] { true, true, true, true }, 0, 100, "transport", 20, false, false, true });
            CheckPixels(bmp, clip, "pool row y=" + y);
        }
    }

    static void CheckPixels(Bitmap bmp, Rectangle clip, string label)
    {
        bool inkInside = false;
        for (int py = 0; py < bmp.Height; py++)
            for (int x = 0; x < bmp.Width; x++)
                if (bmp.GetPixel(x, py).ToArgb() != Color.Black.ToArgb())
                {
                    if (!clip.Contains(x, py)) throw new Exception(label + " painted outside clip at " + x + "," + py);
                    inkInside = true;
                }
        Require(inkInside, label + " did not paint inside the clip");
    }

    static void CheckDeckClipping()
    {
        DeckPage page = (DeckPage)FormatterServices.GetUninitializedObject(typeof(DeckPage));
        Slot slot = new Slot { Name = "Infantry", Costs = new int[] { 1, 1, 2 } };
        slot.Cards.Add(new Card { Unit = "Example", Quantity = 6, Vet = 1, UnitPrice = 50, Transport = "Truck", TransportPrice = 20 });
        typeof(DeckPage).GetField("slots", Private).SetValue(page, new Slot[] { slot });
        Rectangle deck = new Rectangle(20, 0, 650, 100);
        foreach (string method in new string[] { "DrawSlotHeader", "DrawDeckCard" })
        foreach (int y in new int[] { 30, 43 })
        using (Bitmap bmp = new Bitmap(700, 100))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.Black);
            Rectangle clip = new Rectangle(0, 40, 700, 12);
            g.SetClip(clip);
            typeof(DeckPage).GetMethod(method, Private).Invoke(page, new object[] { g, deck, slot, 0, y });
            CheckPixels(bmp, clip, method + " y=" + y);
        }
    }

    [STAThread]
    static int Main()
    {
        try
        {
            Application.EnableVisualStyles();
            CheckSnapshotDelete();
            CheckPoolClipping();
            CheckDeckClipping();
            Console.WriteLine("DECK FIX CHECK OK: locked/malformed source, rollback, successful deletion, clipping");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine("DECK FIX CHECK FAILED: " + ex); return 1; }
    }
}
