using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

/// <summary>Deck Studio WebView2 host (Round 9). The HTML template is embedded byte-for-byte.</summary>
public class UnitDeckWebPanel : Panel
{
    const string AssetHost = "https://warnerd-assets.local/";
    const string DeckIconHost = "https://warnerd-deck-icons.local/";
    const string HtmlResource = "deck.builder.view.html";

    WebView2 browser;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
    bool pageReady, failed, disposed, initStarted;
    int initAttempts, recoveryAttempts;
    System.Windows.Forms.Timer retryTimer;
    string theme = "yellow", lang = "zh";
    string pendingInitJson;
    Dictionary<string, object> lastDraft;
    Dictionary<string, object> lastDraftDeck;
    string lastDraftSerialized = "";
    bool dirty;
    string lastView = "hangar", lastTab = "edit", lastDeckName = "", lastDivId = "";
    int lastCardCount;
    int overwriteDecision = -1;   // -1 ask, 0 reject, 1 accept (test hook)
    string cacheVersion;
    Dictionary<string, List<Slot>> slotCache = new Dictionary<string, List<Slot>>(StringComparer.OrdinalIgnoreCase);
    SnapshotBundle bundle;

    public event EventHandler FallbackNeeded;
    public event EventHandler<string> UnitDetailRequested;
    public event EventHandler<string> UnitCompareRequested;

    public bool IsReady { get { return pageReady && !failed; } }
    public bool Failed { get { return failed; } }
    public bool IsDirty { get { return dirty; } }
    public string LastDraftSerialized { get { return lastDraftSerialized; } }
    public string LastDeckName { get { return lastDeckName; } }
    public int LastCardCount { get { return lastCardCount; } }

    public UnitDeckWebPanel()
    {
        BackColor = Endfield.BgBase;
        DoubleBuffered = true;
        theme = Endfield.Wuling ? "cyan" : "yellow";
        lang = AppState.DetailEnglish ? "en" : "zh";
        browser = NewBrowser();
        Controls.Add(browser);
    }

    WebView2 NewBrowser()
    {
        WebView2 b = new WebView2();
        b.Dock = DockStyle.Fill;
        b.DefaultBackgroundColor = Endfield.BgBase;
        b.Leave += delegate { try { BeginInvoke(new Action(CloseTransient)); } catch { } };
        return b;
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        StartInitialize();
    }

    void StartInitialize()
    {
        if (initStarted || disposed || !Visible || !IsHandleCreated) return;
        EnsureStarted();
    }

    public void EnsureStarted()
    {
        if (initStarted || disposed || !IsHandleCreated) return;
        initStarted = true;
        try { CreateControl(); browser.CreateControl(); } catch { }
        BeginInitialize();
    }

    public void SetTheme(bool wuling)
    {
        theme = wuling ? "cyan" : "yellow";
        // Drop a pre-ready init snapshot so page-ready rebuilds it with the current theme/round.
        if (!IsReady) pendingInitJson = null;
        Dictionary<string, object> m = Message("setTheme", "theme", theme);
        m["round"] = Endfield.Radius > 0;
        SendNow(m);
    }

    public void SetLang(bool en)
    {
        lang = en ? "en" : "zh";
        if (!IsReady) pendingInitJson = null;
        SendNow(Message("setLang", "lang", lang));
    }

    public void CloseTransient()
    {
        if (IsReady) Post(Message("closeTransient"));
    }

    public void Clear()
    {
        dirty = false;
        lastDraft = null;
        lastDraftDeck = null;
        lastDraftSerialized = "";
        lastDeckName = "";
        lastDivId = "";
        lastCardCount = 0;
        pendingInitJson = null;
        if (IsReady) Post(Message("clear"));
    }

    /// <summary>Version switch / data reload: drop caches and draft, re-send setInit.</summary>
    public void RefreshForVersion()
    {
        cacheVersion = null;
        divisionCache = null;
        divisionVersion = null;
        slotCache.Clear();
        bundle = null;
        dirty = false;
        lastDraft = null;
        lastDraftDeck = null;
        lastDraftSerialized = "";
        SendInit(true);
    }

    public void SendInit(bool resetCache)
    {
        pendingInitJson = BuildInitJson(resetCache);
        if (IsReady)
        {
            PostRaw(pendingInitJson);
            pendingInitJson = null;
            if (dirty && lastDraft != null) SendRestoreDraft();
        }
    }

    string BuildInitJson(bool resetCache)
    {
        Dictionary<string, object> m = Message("setInit");
        m["theme"] = theme;
        m["lang"] = lang;
        m["round"] = Endfield.Radius > 0;
        m["version"] = AppState.CurrentVersion ?? "";
        m["sourceLabel"] = DivisionCatalog.SourceLabel ?? "";
        m["resetCache"] = resetCache;
        List<object> divs = BuildDivisions();
        m["error"] = divs.Count == 0 ? (DivisionCatalog.LastError ?? "当前快照未绑定师团数据") : "";
        m["divisions"] = divs;
        m["savedDecks"] = BuildSavedDecks();
        return json.Serialize(m);
    }

    void SendRestoreDraft()
    {
        if (lastDraft == null) return;
        Dictionary<string, object> m = Message("restoreDraft");
        m["draft"] = lastDraft;
        Post(m);
    }

    // ================= divisions / decks =================

    List<DivisionItem> divisionCache;
    string divisionVersion;

    List<DivisionItem> Divisions()
    {
        if (divisionCache != null && divisionVersion == AppState.CurrentVersion) return divisionCache;
        divisionVersion = AppState.CurrentVersion;
        try { divisionCache = DivisionCatalog.LoadForSnapshot(AppState.CurrentVersion); }
        catch { divisionCache = new List<DivisionItem>(); }
        return divisionCache;
    }

    DivisionItem FindDivision(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (DivisionItem d in Divisions())
        {
            if (string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(d.Descriptor, id, StringComparison.OrdinalIgnoreCase)) return d;
        }
        return null;
    }

    static string Coalition(string country)
    {
        string c = (country ?? "").ToUpperInvariant();
        if (c == "SOV" || c == "DDR" || c == "RDA" || c == "POL" || c == "TCH" || c == "CZE" ||
            c == "CUB" || c == "VEN" || c == "HON" || c == "ALB") return "PACT";
        return "NATO";
    }

    List<object> BuildDivisions()
    {
        List<object> list = new List<object>();
        foreach (DivisionItem d in Divisions())
        {
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["id"] = d.Id;
            o["descriptor"] = d.Descriptor;
            o["zh"] = d.Zh;
            o["en"] = d.En;
            o["country"] = d.Country;
            o["co"] = Coalition(d.Country);
            o["maxAP"] = d.MaxAP;
            list.Add(o);
        }
        return list;
    }

    List<Slot> GetSlots(DivisionItem div)
    {
        if (div == null) return null;
        string key = div.Id ?? "";
        List<Slot> cached;
        if (slotCache.TryGetValue(key, out cached)) return cached;
        string err;
        List<Slot> slots = DeckService.LoadSlots(div, out err);
        slotCache[key] = slots;
        return slots;
    }

    static int VetQty(PoolUnit u, int vet)
    {
        if (u == null || u.Quantities == null) return 1;
        if (vet >= 0 && vet < u.Quantities.Length && u.Quantities[vet] > 0) return u.Quantities[vet];
        return 1;
    }

    static PoolUnit FindPool(Slot s, string unitId, string unitName)
    {
        if (s == null) return null;
        if (!string.IsNullOrEmpty(unitId))
            foreach (PoolUnit u in s.Pool)
                if (string.Equals(u.UnitId, unitId, StringComparison.OrdinalIgnoreCase)) return u;
        if (!string.IsNullOrEmpty(unitName))
        {
            PoolUnit hit = null;
            foreach (PoolUnit u in s.Pool)
            {
                if (!string.Equals(u.Name, unitName, StringComparison.OrdinalIgnoreCase)) continue;
                if (hit != null) return null;   // ambiguous display name: never guess
                hit = u;
            }
            return hit;
        }
        return null;
    }

    List<object> BuildSavedDecks()
    {
        List<object> list = new List<object>();
        foreach (DeckFileInfo info in DeckStore.List())
        {
            DeckFile f = DeckStore.Load(info.Path);
            if (f == null) continue;
            DivisionItem div = FindDivision(f.Division);
            string divId = div == null ? f.Division : div.Id;
            List<Slot> slots = div == null ? null : GetSlots(div);

            List<object> cards = new List<object>();
            int usedAP = 0, totalCP = 0;
            Dictionary<string, int> perCat = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (DeckCardRecord rec in f.Cards)
            {
                Slot slot = null;
                if (slots != null) foreach (Slot s in slots) if (string.Equals(s.Name, rec.Slot, StringComparison.OrdinalIgnoreCase)) { slot = s; break; }
                PoolUnit u = slot == null ? null : FindPool(slot, rec.UnitId, rec.Unit);
                string unitId = u != null ? u.UnitId : (string.IsNullOrEmpty(rec.UnitId) ? (rec.Unit ?? "") : rec.UnitId);
                string unitName = u != null ? u.Name : (rec.Unit ?? unitId);
                int vet = rec.Vet;
                if (vet < 0 || vet > 3) vet = 0;
                int qty = VetQty(u, vet);
                string transportId = null, transportName = rec.Transport;
                if (u != null && !string.IsNullOrEmpty(rec.Transport))
                {
                    for (int i = 0; i < u.Transports.Count; i++)
                        if (string.Equals(u.Transports[i], rec.Transport, StringComparison.OrdinalIgnoreCase) ||
                            (i < u.TransportIds.Count && string.Equals(u.TransportIds[i], rec.Transport, StringComparison.OrdinalIgnoreCase)))
                        { transportId = u.TransportIds[i]; transportName = u.Transports[i]; break; }
                }
                int slotCost = 1;
                if (slot != null && slot.Costs != null)
                {
                    int idx; perCat.TryGetValue(rec.Slot, out idx);
                    if (idx < slot.Costs.Length) slotCost = slot.Costs[idx];
                    perCat[rec.Slot] = idx + 1;
                }
                usedAP += slotCost;
                totalCP += (rec.UnitPrice + rec.TransportPrice) * qty;

                Dictionary<string, object> c = new Dictionary<string, object>();
                c["uid"] = "saved_" + list.Count + "_" + cards.Count;
                c["cat"] = rec.Slot;
                c["unitId"] = unitId;
                c["unitName"] = unitName;
                c["vet"] = vet;
                c["transportId"] = transportId;
                c["transportName"] = transportName;
                c["qty"] = qty;
                c["unitPrice"] = rec.UnitPrice;
                c["transportPrice"] = rec.TransportPrice;
                cards.Add(c);
            }
            int maxAP = div == null ? 50 : div.MaxAP;
            Dictionary<string, object> o = new Dictionary<string, object>();
            o["id"] = Path.GetFileNameWithoutExtension(info.Path);
            o["path"] = info.Path;
            o["name"] = f.Name;
            o["divId"] = divId;
            o["divZh"] = div == null ? (f.DivisionName ?? divId) : div.Zh;
            o["divEn"] = div == null ? (f.DivisionName ?? divId) : div.En;
            o["country"] = div == null ? "" : div.Country;
            o["co"] = div == null ? "NATO" : Coalition(div.Country);
            o["updatedAt"] = f.Updated;
            o["usedAP"] = Math.Min(usedAP, maxAP);
            o["maxAP"] = maxAP;
            o["totalCP"] = totalCP;
            o["totalCards"] = cards.Count;
            o["cards"] = cards;
            list.Add(o);
        }
        return list;
    }

    // ================= division data =================

    SnapshotBundle Bundle()
    {
        if (bundle != null && cacheVersion == AppState.CurrentVersion) return bundle;
        cacheVersion = AppState.CurrentVersion;
        divisionCache = null;
        try { bundle = SnapshotService.LoadCache(AppState.CurrentVersion); } catch { bundle = null; }
        if (bundle == null) { try { bundle = SnapshotService.LoadDir(DivisionCatalog.VersionDir); } catch { } }
        return bundle;
    }

    void SendDivisionData(string divId)
    {
        Dictionary<string, object> res = BuildDivisionData(divId);
        if (res != null) Post(res);
    }

    public Dictionary<string, object> BuildDivisionData(string divId)
    {
        DivisionItem div = FindDivision(divId);
        if (div == null)
        {
            Dictionary<string, object> err = Message("setDivisionData", "divId", divId);
            err["error"] = "找不到师团：" + divId;
            return err;
        }
        string loadError;
        DateTime t0 = DateTime.Now;
        List<Slot> slots = DeckService.LoadSlots(div, out loadError);
        Log("division " + div.Id + " LoadSlots=" + (int)(DateTime.Now - t0).TotalMilliseconds + "ms slots=" + (slots == null ? -1 : slots.Count));
        if (slots == null)
        {
            slotCache.Remove(div.Id ?? "");
            Dictionary<string, object> err = Message("setDivisionData", "divId", div.Id);
            err["error"] = loadError ?? "该师团卡池加载失败";
            return err;
        }
        slotCache[div.Id] = slots;

        Dictionary<string, object> slotMap = new Dictionary<string, object>();
        Dictionary<string, object> unitMap = new Dictionary<string, object>();
        Dictionary<string, string> transportNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> transportPrices = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (Slot s in slots)
        {
            List<object> pool = new List<object>();
            foreach (PoolUnit u in s.Pool)
            {
                Dictionary<string, object> p = new Dictionary<string, object>();
                p["id"] = u.UnitId;
                p["mp"] = u.MaxPack;
                p["mpKnown"] = u.MaxPackKnown;
                p["q"] = PadQuants(u.Quantities);
                p["wot"] = u.WithoutTransport;
                p["tr"] = new List<string>(u.TransportIds);
                pool.Add(p);
                if (!unitMap.ContainsKey(u.UnitId)) unitMap[u.UnitId] = UnitObject(u.UnitId, u.Name, u.UnitPrice);
                for (int i = 0; i < u.TransportIds.Count; i++)
                {
                    string tid = u.TransportIds[i];
                    if (string.IsNullOrEmpty(tid)) continue;
                    if (!transportNames.ContainsKey(tid)) transportNames[tid] = i < u.Transports.Count ? u.Transports[i] : tid;
                    if (!transportPrices.ContainsKey(tid)) transportPrices[tid] = i < u.TransportPrices.Count ? u.TransportPrices[i] : 0;
                }
            }
            Dictionary<string, object> so = new Dictionary<string, object>();
            so["costs"] = s.Costs == null ? new int[0] : s.Costs;
            so["pool"] = pool;
            slotMap[s.Name] = so;
        }
        foreach (KeyValuePair<string, string> kv in transportNames)
            if (!unitMap.ContainsKey(kv.Key)) unitMap[kv.Key] = UnitObject(kv.Key, kv.Value, transportPrices.ContainsKey(kv.Key) ? transportPrices[kv.Key] : 0);
        Log("division " + div.Id + " units=" + unitMap.Count + " total=" + (int)(DateTime.Now - t0).TotalMilliseconds + "ms");

        Dictionary<string, object> d = Message("setDivisionData", "divId", div.Id);
        d["error"] = null;
        d["slots"] = slotMap;
        d["units"] = unitMap;
        Dictionary<string, object> meta = new Dictionary<string, object>();
        meta["id"] = div.Id; meta["zh"] = div.Zh; meta["en"] = div.En;
        meta["country"] = div.Country; meta["co"] = Coalition(div.Country); meta["maxAP"] = div.MaxAP;
        d["div"] = meta;
        return d;
    }

    static int[] PadQuants(int[] q)
    {
        int[] r = new int[4];
        if (q != null) for (int i = 0; i < 4 && i < q.Length; i++) r[i] = q[i];
        return r;
    }

    Dictionary<string, object> UnitObject(string id, string fallbackName, int fallbackPrice)
    {
        SnapshotBundle b = Bundle();
        PatchNotesCore.UnitInfo ui = null;
        if (b != null && b.Data != null && !string.IsNullOrEmpty(id))
        {
            b.Data.Units.TryGetValue("Unit_" + id, out ui);
            if (ui == null) b.Data.Units.TryGetValue(id, out ui);
        }
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["id"] = id;
        if (ui == null)
        {
            d["name"] = fallbackName ?? id;
            d["price"] = fallbackPrice;
            d["hp"] = 0; d["fav"] = 0; d["speed"] = 0; d["roadSpeed"] = 0; d["bestAp"] = 0;
            d["maxRngG"] = 0; d["maxRngH"] = 0; d["maxRngA"] = 0;
            d["era"] = false; d["aps"] = false; d["aaRadar"] = false; d["sead"] = false;
            d["ecm"] = 0; d["supply"] = 0; d["specs"] = new List<string>(); d["w"] = new List<string>();
            d["isCmd"] = false; d["recoTier"] = 0;
            string fallbackIcon = DeckUnitIcons.ResolveFileName(id);
            d["cardImgUrl"] = string.IsNullOrEmpty(fallbackIcon) ? null : DeckIconHost + Uri.EscapeDataString(fallbackIcon);
            return d;
        }
        List<PatchNotesCore.WeaponSig> weapons = null;
        if (b != null && b.Data != null) b.Data.Weapons.TryGetValue(ui.Id, out weapons);
        if (weapons == null) weapons = new List<PatchNotesCore.WeaponSig>();
        double bestAp = 0, rngG = 0, rngH = 0, rngA = 0;
        bool aps = false, sead = false;
        List<string> wnames = new List<string>();
        foreach (PatchNotesCore.WeaponSig w in weapons)
        {
            if (w == null) continue;
            if (w.Penetration.HasValue && w.Penetration.Value > bestAp) bestAp = w.Penetration.Value;
            double v;
            if (w.Params.TryGetValue("MaximumRangeGRU", out v) && v > rngG) rngG = v;
            if (w.Params.TryGetValue("MaximumRangeHelicopterGRU", out v) && v > rngH) rngH = v;
            if (w.Params.TryGetValue("MaximumRangeAirplaneGRU", out v) && v > rngA) rngA = v;
            string traits = w.Traits ?? "";
            if (traits.IndexOf("activeprotection", StringComparison.OrdinalIgnoreCase) >= 0) aps = true;
            if (traits.IndexOf("sead", StringComparison.OrdinalIgnoreCase) >= 0) sead = true;
            if (w.Params.TryGetValue("MaximumRangeProjectileGRU", out v) && v > 0) aps = true;
            if (!string.IsNullOrEmpty(w.Ammo) && wnames.Count < 8) wnames.Add(w.Ammo);
        }
        d["id"] = id;
        if (b == null) b = new SnapshotBundle();
        if (b.Tokens == null) b.Tokens = new Dictionary<string, string>();
        d["name"] = ui.Display(b.Tokens);
        d["price"] = (int)Dub(ui.Price);
        d["hp"] = (int)Dub(ui.Hp);
        d["fav"] = (int)ArmorDub(ui.ArmorFront);
        d["speed"] = (int)Dub(ui.Speed);
        d["roadSpeed"] = (int)Dub(ui.RoadSpeed);
        d["bestAp"] = (int)Math.Round(bestAp);
        d["maxRngG"] = (int)Math.Round(rngG);
        d["maxRngH"] = (int)Math.Round(rngH);
        d["maxRngA"] = (int)Math.Round(rngA);
        d["era"] = Bool(ui.Era);
        d["aps"] = aps;
        d["aaRadar"] = !string.IsNullOrEmpty(ui.AaRadar) && ui.AaRadar != "0" && !string.Equals(ui.AaRadar.Trim(), "false", StringComparison.OrdinalIgnoreCase);
        d["sead"] = sead;
        double ecm = Dub(ui.Ecm);
        d["ecm"] = (int)Math.Round(Math.Abs(ecm) * 100.0);
        d["supply"] = (int)Dub(ui.SupplyCapacity);
        d["specs"] = ui.Specialties == null ? new List<string>() : new List<string>(ui.Specialties);
        UnitRoleClassifier.Attach(d, ui);
        d["w"] = wnames;
        string deckIcon = DeckUnitIcons.ResolveFileName(ui.Id);
        if (string.IsNullOrEmpty(deckIcon)) deckIcon = DeckUnitIcons.ResolveFileName(id);
        d["cardImgUrl"] = string.IsNullOrEmpty(deckIcon) ? null : DeckIconHost + Uri.EscapeDataString(deckIcon);
        return d;
    }

    // ================= messages from JS =================

    void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        Dictionary<string, object> msg = null;
        try { msg = json.DeserializeObject(e.WebMessageAsJson) as Dictionary<string, object>; } catch { }
        if (msg == null) return;
        HandleMessage(msg);
    }

    public void HandleMessageForTest(Dictionary<string, object> msg) { if (msg != null) HandleMessage(msg); }

    void HandleMessage(Dictionary<string, object> msg)
    {
        string type = Convert.ToString(msg.ContainsKey("type") ? msg["type"] : null);
        try
        {
            if (type == "ready")
            {
                pageReady = true;
                recoveryAttempts = 0;
                Log("page ready dirty=" + dirty + " draft=" + (lastDraft != null));
                if (string.IsNullOrEmpty(pendingInitJson)) pendingInitJson = BuildInitJson(true);
                PostRaw(pendingInitJson);
                pendingInitJson = null;
                if (dirty && lastDraft != null)
                {
                    SendRestoreDraft();
                    string did = lastDivId;
                    if (string.IsNullOrEmpty(did)) did = Str(lastDraft, "divId");
                    if (!string.IsNullOrEmpty(did)) SendDivisionData(did);
                }
            }
            else if (type == "loadDivision") SendDivisionData(Str(msg, "divId"));
            else if (type == "dirtyChanged") HandleDirty(msg);
            else if (type == "saveDeck") Post(SaveDeck(AsDict(msg, "deck")));
            else if (type == "duplicateDeck") Post(DuplicateDeck(Str(msg, "path"), Str(msg, "newName")));
            else if (type == "deleteDeck") Post(DeleteDeck(Str(msg, "path")));
            else if (type == "encodeDeckCode") Post(EncodeDeck(AsDict(msg, "deck")));
            else if (type == "decodeDeckCode") Post(DecodeDeck(Str(msg, "code")));
            else if (type == "importDeckJsonFile") Post(ImportDeckFile());
            else if (type == "importDeckJsonText") Post(ImportDeckText(Str(msg, "text"), Str(msg, "fileName")));
            else if (type == "exportDeckJson") Post(ExportDeckJson(AsDict(msg, "deck")));
            else if (type == "savePosterJpg") Post(SavePoster(Str(msg, "fileName"), Str(msg, "base64")));
            else if (type == "loadPosterIcons") Post(LoadPosterIcons(AsList(msg, "unitIds")));
            else if (type == "copyImagePng") Post(CopyImage(Str(msg, "base64")));
            else if (type == "copyText") Post(CopyText(Str(msg, "text"), Str(msg, "label")));
            else if (type == "openUnitDetail") Raise(UnitDetailRequested, Str(msg, "unitId"));
            else if (type == "openUnitCompare") Raise(UnitCompareRequested, Str(msg, "unitId"));
        }
        catch (Exception ex)
        {
            Log("message " + type + " failed: " + ex);
            Dictionary<string, object> err = Message("actionResult", "action", type ?? "");
            err["ok"] = false; err["error"] = ex.GetType().Name + ": " + ex.Message;
            Post(err);
        }
    }

    void HandleDirty(Dictionary<string, object> msg)
    {
        dirty = BoolVal(msg, "dirty");
        lastView = Str(msg, "view") ?? "";
        lastTab = Str(msg, "studioTab") ?? "";
        lastDeckName = Str(msg, "deckName") ?? "";
        lastDivId = Str(msg, "divId") ?? "";
        lastCardCount = IntVal(msg, "cardCount");
        lastDraft = AsDict(msg, "draft");
        lastDraftDeck = null;
        if (lastDraft != null)
        {
            object ser;
            if (lastDraft.TryGetValue("serialized", out ser))
            {
                lastDraftDeck = ser as Dictionary<string, object>;
                if (lastDraftDeck == null && ser is string)
                {
                    try { lastDraftDeck = json.DeserializeObject((string)ser) as Dictionary<string, object>; } catch { lastDraftDeck = null; }
                }
            }
        }
        lastDraftSerialized = lastDraftDeck == null ? "" : json.Serialize(lastDraftDeck);
    }

    // ================= deck save / list =================

    Dictionary<string, object> SaveDeck(Dictionary<string, object> deck)
    {
        string error;
        Dictionary<string, object> res = SaveDeckCore(deck, out error);
        if (res != null) return res;
        Dictionary<string, object> fail = Message("deckSaved");
        fail["ok"] = false;
        fail["error"] = error ?? "保存失败";
        return fail;
    }

    Dictionary<string, object> SaveDeckCore(Dictionary<string, object> deck, out string error)
    {
        error = null;
        if (deck == null) { error = "卡组为空"; return null; }
        string name = (Str(deck, "name") ?? "").Trim();
        string division = Str(deck, "division") ?? "";
        string divisionName = Str(deck, "divisionName") ?? "";
        List<object> cards = AsList(deck, "cards");
        if (name.Length == 0) { error = "卡组名为空"; return null; }
        if (division.Length == 0) { error = "师团为空"; return null; }
        if (cards == null || cards.Count == 0) { error = "卡组没有卡"; return null; }

        List<DeckCardRecord> records = new List<DeckCardRecord>();
        foreach (object o in cards)
        {
            Dictionary<string, object> c = o as Dictionary<string, object>;
            if (c == null) continue;
            DeckCardRecord r = new DeckCardRecord();
            r.Slot = Str(c, "slot") ?? "";
            r.UnitId = Str(c, "unitId") ?? "";
            r.Unit = Str(c, "unit") ?? "";
            r.Vet = IntVal(c, "vet");
            r.Transport = Str(c, "transport");
            r.UnitPrice = IntVal(c, "unitPrice");
            r.TransportPrice = IntVal(c, "transportPrice");
            records.Add(r);
        }

        string oldPath = Str(deck, "path");
        string target = DeckStore.PathFor(name);
        bool targetExists = File.Exists(target);
        bool targetIsSameDeck = !string.IsNullOrEmpty(oldPath) && SamePath(oldPath, target);
        if (targetExists && !targetIsSameDeck && !ConfirmOverwrite(target))
        {
            error = "目标卡组已存在：" + Path.GetFileName(target) + "；请换名或确认覆盖";
            return null;
        }
        string saved = DeckStore.Save(name, division, divisionName, records);
        if (saved == null) { error = DeckStore.LastError ?? "保存失败"; return null; }
        // Rename/move: write the edited deck to the new file first, then remove the old file.
        if (!string.IsNullOrEmpty(oldPath) && IsInsideDeckDir(oldPath) && !SamePath(oldPath, saved))
        {
            try { File.Delete(oldPath); }
            catch (Exception ex) { Log("rename cleanup failed " + oldPath + ": " + ex.Message); }
        }

        dirty = false;
        Dictionary<string, object> res = Message("deckSaved");
        res["ok"] = true;
        res["id"] = Path.GetFileNameWithoutExtension(saved);
        res["path"] = saved;
        res["name"] = name;
        res["savedDecks"] = BuildSavedDecks();
        res["message"] = "已保存 " + records.Count + " 张卡到本地卡组库";
        return res;
    }

    bool ConfirmOverwrite(string target)
    {
        if (overwriteDecision == 0) return false;
        if (overwriteDecision == 1) return true;
        string msg = "同名卡组已存在：\n" + target + "\n\n是否覆盖该卡组？\n（选“否”可回到工作台改名后重试）";
        Form owner = FindForm();
        DialogResult r = owner == null
            ? MessageBox.Show(msg, "保存卡组", MessageBoxButtons.YesNo, MessageBoxIcon.Warning)
            : MessageBox.Show(owner, msg, "保存卡组", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        return r == DialogResult.Yes;
    }

    public void SetOverwriteDecisionForTest(int decision) { overwriteDecision = decision; }

    /// <summary>Synchronous save used by ConfirmVersionChange (no async race).</summary>
    public bool SaveDraft(out string error)
    {
        error = null;
        if (!dirty) return true;
        Dictionary<string, object> deck = lastDraftDeck;
        if (deck == null && !string.IsNullOrEmpty(lastDraftSerialized))
        {
            try { deck = json.DeserializeObject(lastDraftSerialized) as Dictionary<string, object>; } catch { }
        }
        if (deck == null) { error = "草稿为空或结构无效，无法保存"; return false; }
        string err;
        Dictionary<string, object> res = SaveDeckCore(deck, out err);
        if (res == null) { error = err; return false; }
        dirty = false;
        return true;
    }

    Dictionary<string, object> DuplicateDeck(string path, string newName)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "duplicateDeck");
        if (!IsInsideDeckDir(path)) { res["ok"] = false; res["error"] = "非法卡组路径"; return res; }
        string saved = DeckStore.Duplicate(path, newName);
        if (saved == null) { res["ok"] = false; res["error"] = DeckStore.LastError ?? "克隆失败"; return res; }
        res["ok"] = true;
        res["message"] = "已克隆卡组";
        Dictionary<string, object> list = Message("setSavedDecks", "savedDecks", BuildSavedDecks());
        list["selectId"] = Path.GetFileNameWithoutExtension(saved);
        Post(list);
        return res;
    }

    Dictionary<string, object> DeleteDeck(string path)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "deleteDeck");
        if (!IsInsideDeckDir(path)) { res["ok"] = false; res["error"] = "非法卡组路径"; return res; }
        try
        {
            if (!File.Exists(path)) { res["ok"] = false; res["error"] = "卡组文件不存在"; return res; }
            File.Delete(path);
            res["ok"] = true;
            res["message"] = "已删除本地卡组";
            Dictionary<string, object> list = Message("setSavedDecks", "savedDecks", BuildSavedDecks());
            Post(list);
            return res;
        }
        catch (Exception ex)
        {
            res["ok"] = false; res["error"] = ex.GetType().Name + ": " + ex.Message;
            return res;
        }
    }

    static bool IsInsideDeckDir(string path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        try
        {
            string dir = Path.GetFullPath(DeckStore.Dir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(path);
            return full.StartsWith(dir, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
        }
        catch { return false; }
    }

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    // ================= codes =================

    Dictionary<string, object> EncodeDeck(Dictionary<string, object> deck)
    {
        Dictionary<string, object> res = Message("codeEncoded");
        string error;
        string code = EncodeDeckCore(deck, out error);
        if (code == null) { res["ok"] = false; res["error"] = error; return res; }
        res["ok"] = true;
        res["code"] = code;
        return res;
    }

    string EncodeDeckCore(Dictionary<string, object> deck, out string error)
    {
        error = null;
        if (deck == null) { error = "卡组为空"; return null; }
        string divId = Str(deck, "division") ?? "";
        DivisionItem div = FindDivision(divId);
        if (div == null) { error = "找不到师团：" + divId; return null; }
        if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { error = DeckCodec.LastError ?? "卡组码索引不可用"; return null; }
        List<Slot> slots = GetSlots(div);
        if (slots == null) { error = "师团卡池不可用"; return null; }
        foreach (Slot s in slots) s.Cards.Clear();
        List<object> cards = AsList(deck, "cards");
        if (cards == null || cards.Count == 0) { error = "卡组没有卡"; return null; }
        foreach (object o in cards)
        {
            Dictionary<string, object> c = o as Dictionary<string, object>;
            if (c == null) continue;
            string cat = Str(c, "slot") ?? "";
            Slot s = null;
            foreach (Slot x in slots) if (string.Equals(x.Name, cat, StringComparison.OrdinalIgnoreCase)) { s = x; break; }
            if (s == null) continue;
            PoolUnit u = FindPool(s, Str(c, "unitId"), Str(c, "unit"));
            if (u == null) continue;
            Card card = new Card();
            card.UnitId = u.UnitId; card.Unit = u.Name;
            card.Vet = Math.Max(0, Math.Min(3, IntVal(c, "vet")));
            string tid = Str(c, "transportId");
            string tname = Str(c, "transport");
            int ti = -1;
            for (int i = 0; i < u.TransportIds.Count; i++)
            {
                if (!string.IsNullOrEmpty(tid) && string.Equals(u.TransportIds[i], tid, StringComparison.OrdinalIgnoreCase)) { ti = i; break; }
                if (!string.IsNullOrEmpty(tname) && string.Equals(u.Transports[i], tname, StringComparison.OrdinalIgnoreCase)) { ti = i; break; }
            }
            if (ti >= 0)
            {
                card.TransportId = u.TransportIds[ti]; card.Transport = u.Transports[ti];
                card.TransportPrice = u.TransportPrices[ti];
            }
            card.UnitPrice = u.UnitPrice;
            card.Quantity = VetQty(u, card.Vet);
            s.Cards.Add(card);
        }
        return DeckCodec.Encode(slots.ToArray(), div, out error);
    }

    Dictionary<string, object> DecodeDeck(string code)
    {
        Dictionary<string, object> res = Message("codeDecoded");
        if (!DeckCodec.Ensure(DivisionCatalog.VersionDir)) { res["ok"] = false; res["error"] = DeckCodec.LastError ?? "卡组码索引不可用"; return res; }
        DeckCodeData data = DeckCodec.Decode(code);
        if (data == null) { res["ok"] = false; res["error"] = DeckCodec.LastError ?? "解码失败"; return res; }
        if (data.Modded) { res["ok"] = false; res["error"] = "该卡组码标记为 modded=true，拒绝导入。"; return res; }
        string divName = DeckCodec.DivisionName(data.DivisionCode);
        DivisionItem div = FindDivision(divName);
        if (div == null)
            foreach (DivisionItem d in Divisions())
                if (string.Equals(d.Descriptor, divName, StringComparison.OrdinalIgnoreCase)) { div = d; break; }
        if (div == null) { res["ok"] = false; res["error"] = "当前快照找不到该师团：" + (divName ?? data.DivisionCode.ToString()); return res; }

        List<Slot> slots = GetSlots(div);
        if (slots == null) { res["ok"] = false; res["error"] = "师团卡池不可用"; return res; }
        List<RawCard> raw = new List<RawCard>();
        foreach (DeckCodeCard cc in data.Cards)
        {
            string unitName = DeckCodec.UnitName(cc.UnitCode) ?? "";
            Slot hit = null;
            PoolUnit hitUnit = null;
            foreach (Slot s in slots)
            {
                foreach (PoolUnit p in s.Pool)
                    if (string.Equals(p.UnitId, unitName, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(p.Name, unitName, StringComparison.OrdinalIgnoreCase)) { hit = s; hitUnit = p; break; }
                if (hitUnit != null) break;
            }
            RawCard r = new RawCard();
            r.Slot = hit == null ? "" : hit.Name;
            r.UnitId = hitUnit == null ? unitName : hitUnit.UnitId;
            r.Unit = hitUnit == null ? unitName : hitUnit.Name;
            r.Vet = cc.Vet;
            r.Transport = cc.TransportCode > 0 ? (DeckCodec.UnitName(cc.TransportCode) ?? "") : null;
            raw.Add(r);
        }
        List<string> warnings;
        string error;
        int usedAP;
        List<Dictionary<string, object>> accepted = ValidateCards(div, slots, raw, false, out warnings, out error, out usedAP);
        if (error != null) { res["ok"] = false; res["error"] = error; res["warnings"] = warnings; return res; }
        res["ok"] = true;
        res["divId"] = div.Id;
        res["divZh"] = div.Zh;
        res["divEn"] = div.En;
        res["country"] = div.Country;
        res["usedAP"] = usedAP;
        res["maxAP"] = div.MaxAP;
        res["cards"] = accepted;
        res["warnings"] = warnings;
        return res;
    }

    // ================= import / export =================

    Dictionary<string, object> ImportDeckFile()
    {
        Dictionary<string, object> res = Message("deckImported");
        try
        {
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Title = "导入 WARNerd 卡组 JSON";
                f.Filter = "WARNerd 卡组 (*.json)|*.json|所有文件 (*.*)|*.*";
                Form owner = FindForm();
                DialogResult r = owner == null ? f.ShowDialog() : f.ShowDialog(owner);
                if (r != DialogResult.OK) { res["ok"] = false; res["error"] = "已取消导入"; return res; }
                return ImportFileCore(f.FileName);
            }
        }
        catch (Exception ex) { res["ok"] = false; res["error"] = ex.GetType().Name + ": " + ex.Message; return res; }
    }

    Dictionary<string, object> ImportFileCore(string path)
    {
        DeckFile f = DeckStore.Load(path);
        if (f == null) return ImportFail("读取失败：" + (DeckStore.LastError ?? path));
        return ImportDeckFile(f);
    }

    Dictionary<string, object> ImportDeckText(string text, string fileName)
    {
        if (string.IsNullOrEmpty(text)) return ImportFail("JSON 文本为空");
        string temp = Path.Combine(AppState.CacheDir, "_deck-import-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            DeckFile f = DeckStore.Load(temp);
            if (f == null) return ImportFail("JSON 校验失败：" + (DeckStore.LastError ?? "无效卡组"));
            if (string.IsNullOrEmpty(f.Name) && !string.IsNullOrEmpty(fileName))
                f.Name = Path.GetFileNameWithoutExtension(fileName);
            return ImportDeckFile(f);
        }
        catch (Exception ex) { return ImportFail(ex.GetType().Name + ": " + ex.Message); }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch { } }
    }

    Dictionary<string, object> ImportDeckFile(DeckFile f)
    {
        DivisionItem div = FindDivision(f.Division);
        if (div == null) return ImportFail("当前快照找不到该师团：" + f.Division);
        List<Slot> slots = GetSlots(div);
        if (slots == null) return ImportFail("该师团卡池不可用");
        List<RawCard> raw = new List<RawCard>();
        foreach (DeckCardRecord rec in f.Cards)
        {
            RawCard r = new RawCard();
            r.Slot = rec.Slot; r.UnitId = rec.UnitId ?? ""; r.Unit = rec.Unit ?? "";
            r.Vet = rec.Vet; r.Transport = rec.Transport;
            r.UnitPrice = rec.UnitPrice; r.TransportPrice = rec.TransportPrice;
            raw.Add(r);
        }
        List<string> warnings;
        string error;
        int usedAP;
        List<Dictionary<string, object>> accepted = ValidateCards(div, slots, raw, true, out warnings, out error, out usedAP);
        if (error != null) return ImportFail(error);
        Dictionary<string, object> res = Message("deckImported");
        res["ok"] = true;
        Dictionary<string, object> deck = new Dictionary<string, object>();
        deck["id"] = null;
        deck["path"] = null;
        deck["name"] = f.Name;
        deck["divId"] = div.Id;
        deck["divZh"] = div.Zh;
        deck["divEn"] = div.En;
        deck["country"] = div.Country;
        deck["usedAP"] = usedAP;
        deck["maxAP"] = div.MaxAP;
        deck["cards"] = accepted;
        res["deck"] = deck;
        res["warnings"] = warnings;
        res["message"] = "导入完成（" + accepted.Count + " 张卡" + (warnings.Count > 0 ? "，" + warnings.Count + " 条校验修正" : "") + "）";
        return res;
    }

    static Dictionary<string, object> ImportFail(string error)
    {
        Dictionary<string, object> res = Message("deckImported");
        res["ok"] = false;
        res["error"] = error;
        return res;
    }

    Dictionary<string, object> ExportDeckJson(Dictionary<string, object> deck)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "exportDeckJson");
        try
        {
            if (deck == null) { res["ok"] = false; res["error"] = "卡组为空"; return res; }
            string suggested = SafeFileName((Str(deck, "name") ?? "deck") + ".json");
            using (SaveFileDialog f = new SaveFileDialog())
            {
                f.Title = "导出 WARNerd 卡组 JSON";
                f.Filter = "WARNerd 卡组 (*.json)|*.json";
                f.FileName = suggested;
                Form owner = FindForm();
                DialogResult r = owner == null ? f.ShowDialog() : f.ShowDialog(owner);
                if (r != DialogResult.OK) { res["ok"] = false; res["error"] = "已取消导出"; return res; }
                Dictionary<string, object> root = new Dictionary<string, object>();
                root["schema"] = 1;
                root["name"] = Str(deck, "name") ?? "deck";
                root["division"] = Str(deck, "division") ?? "";
                root["divisionName"] = Str(deck, "divisionName") ?? "";
                root["updatedAt"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                List<object> cards = new List<object>();
                List<object> src = AsList(deck, "cards");
                if (src != null) foreach (object o in src)
                {
                    Dictionary<string, object> c = o as Dictionary<string, object>;
                    if (c == null) continue;
                    Dictionary<string, object> x = new Dictionary<string, object>();
                    x["slot"] = Str(c, "slot") ?? "";
                    x["unitId"] = Str(c, "unitId") ?? "";
                    x["unit"] = Str(c, "unit") ?? "";
                    x["vet"] = IntVal(c, "vet");
                    x["transport"] = Str(c, "transport");
                    x["unitPrice"] = IntVal(c, "unitPrice");
                    x["transportPrice"] = IntVal(c, "transportPrice");
                    cards.Add(x);
                }
                root["cards"] = cards;
                File.WriteAllText(f.FileName, json.Serialize(root), new UTF8Encoding(false));
                res["ok"] = true;
                res["message"] = "已导出：" + f.FileName;
                return res;
            }
        }
        catch (Exception ex) { res["ok"] = false; res["error"] = ex.GetType().Name + ": " + ex.Message; return res; }
    }

    Dictionary<string, object> LoadPosterIcons(List<object> unitIds)
    {
        Dictionary<string, object> icons = new Dictionary<string, object>();
        string root = DeckUnitIcons.Root;
        if (unitIds != null && !string.IsNullOrEmpty(root) && Directory.Exists(root))
        {
            int count = 0;
            foreach (object o in unitIds)
            {
                if (count >= 120) break;
                string uid = o == null ? "" : Convert.ToString(o);
                if (string.IsNullOrEmpty(uid) || icons.ContainsKey(uid)) continue;
                string fn = DeckUnitIcons.ResolveFileName(uid);
                if (string.IsNullOrEmpty(fn)) continue;
                string full = Path.Combine(root, fn);
                try
                {
                    if (!File.Exists(full)) continue;
                    byte[] bytes = File.ReadAllBytes(full);
                    icons[uid] = "data:image/png;base64," + Convert.ToBase64String(bytes);
                    count++;
                }
                catch { }
            }
        }
        return Message("posterIcons", "icons", icons);
    }

    Dictionary<string, object> SavePoster(string fileName, string base64)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "savePosterJpg");
        try
        {
            byte[] bytes = Convert.FromBase64String(base64 ?? "");
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) { res["ok"] = false; res["error"] = "战报图不是有效 JPEG"; return res; }
            using (SaveFileDialog f = new SaveFileDialog())
            {
                f.Title = "保存卡组战报图";
                f.Filter = "JPEG 图片 (*.jpg)|*.jpg";
                f.FileName = SafeFileName(string.IsNullOrEmpty(fileName) ? "warnerd-deck.jpg" : fileName);
                Form owner = FindForm();
                DialogResult r = owner == null ? f.ShowDialog() : f.ShowDialog(owner);
                if (r != DialogResult.OK) { res["ok"] = false; res["error"] = "已取消保存"; return res; }
                File.WriteAllBytes(f.FileName, bytes);
                res["ok"] = true;
                res["message"] = "战报图已保存：" + f.FileName;
                return res;
            }
        }
        catch (Exception ex) { res["ok"] = false; res["error"] = ex.GetType().Name + ": " + ex.Message; return res; }
    }

    Dictionary<string, object> CopyImage(string base64)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "copyImagePng");
        try
        {
            byte[] bytes = Convert.FromBase64String(base64 ?? "");
            using (MemoryStream ms = new MemoryStream(bytes))
            using (Image img = Image.FromStream(ms))
            {
                Clipboard.SetImage(img);
                res["ok"] = true;
                res["message"] = "战报图已复制到剪贴板";
            }
            return res;
        }
        catch (Exception ex) { res["ok"] = false; res["error"] = "复制图片失败：" + ex.GetType().Name + ": " + ex.Message; return res; }
    }

    Dictionary<string, object> CopyText(string text, string label)
    {
        Dictionary<string, object> res = Message("actionResult", "action", "copyText");
        try
        {
            if (string.IsNullOrEmpty(text)) { res["ok"] = false; res["error"] = "文本为空"; return res; }
            Clipboard.SetText(text);
            res["ok"] = true;
            res["message"] = (string.IsNullOrEmpty(label) ? "已复制" : label + "已复制：") + text;
            return res;
        }
        catch (Exception ex) { res["ok"] = false; res["error"] = "复制失败：" + ex.GetType().Name + ": " + ex.Message; return res; }
    }

    static string SafeFileName(string name)
    {
        string s = (name ?? "").Trim();
        if (s.Length == 0) s = "deck";
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s;
    }

    // ================= strict validation (P0-1) =================

    class RawCard
    {
        public string Slot, UnitId, Unit, Transport;
        public int Vet, UnitPrice, TransportPrice;
    }

    List<Dictionary<string, object>> ValidateCards(DivisionItem div, List<Slot> slots, List<RawCard> raw,
        bool allowFix, out List<string> warnings, out string error, out int usedAP)
    {
        warnings = new List<string>();
        error = null;
        usedAP = 0;
        List<Dictionary<string, object>> accepted = new List<Dictionary<string, object>>();
        if (slots == null) { error = "师团卡池不可用"; return accepted; }
        Dictionary<string, int> catIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, int> packCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (RawCard r in raw)
        {
            if (r == null) continue;
            string cat = r.Slot ?? "";
            Slot slot = null;
            foreach (Slot s in slots) if (string.Equals(s.Name, cat, StringComparison.OrdinalIgnoreCase)) { slot = s; break; }
            if (slot == null) { warnings.Add("栏位不存在：" + cat); if (!allowFix) { error = "栏位不存在：" + cat; return accepted; } continue; }
            PoolUnit u = FindPool(slot, r.UnitId, r.Unit);
            if (u == null) { warnings.Add("单位不在该师团该栏位：" + (string.IsNullOrEmpty(r.UnitId) ? r.Unit : r.UnitId)); if (!allowFix) { error = "单位不在该师团：" + (r.UnitId ?? r.Unit); return accepted; } continue; }
            int idx; catIndex.TryGetValue(slot.Name, out idx);
            int[] costs = slot.Costs ?? new int[0];
            if (idx >= costs.Length) { warnings.Add(slot.Name + " 栏位已满，跳过 " + u.Name); if (!allowFix) { error = "栏位已满：" + slot.Name; return accepted; } continue; }
            int cost = costs[idx];
            if (usedAP + cost > div.MaxAP) { warnings.Add("超出 " + div.MaxAP + " AP 上限，跳过 " + u.Name); if (!allowFix) { error = "AP 超限：" + usedAP + "+" + cost + " > " + div.MaxAP; return accepted; } continue; }
            int usedP; packCount.TryGetValue(u.UnitId, out usedP);
            if (u.MaxPackKnown && u.MaxPack > 0 && usedP >= u.MaxPack) { warnings.Add("超过单卡上限 (" + u.MaxPack + ")，跳过 " + u.Name); if (!allowFix) { error = "超过 MaxPack：" + u.Name; return accepted; } continue; }

            int vet = r.Vet;
            if (vet < 0 || vet > 3 || u.Vet == null || vet >= u.Vet.Length || !u.Vet[vet])
            {
                int fixV = -1;
                if (u.Vet != null) for (int i = 0; i < u.Vet.Length; i++) if (u.Vet[i]) { fixV = i; break; }
                if (fixV < 0) { warnings.Add("无可用老练度：" + u.Name); if (!allowFix) { error = "无可用老练度：" + u.Name; return accepted; } continue; }
                warnings.Add(u.Name + " 老练度 " + vet + "★ 非法，已修正为 " + fixV + "★");
                if (!allowFix) { error = "老练度非法：" + u.Name + " vet=" + vet; return accepted; }
                vet = fixV;
            }

            int ti = -1;
            bool hasTransport = !string.IsNullOrEmpty(r.Transport);
            for (int i = 0; i < u.Transports.Count; i++)
            {
                if (hasTransport &&
                    (string.Equals(u.Transports[i], r.Transport, StringComparison.OrdinalIgnoreCase) ||
                     (i < u.TransportIds.Count && string.Equals(u.TransportIds[i], r.Transport, StringComparison.OrdinalIgnoreCase)))) { ti = i; break; }
            }
            if (hasTransport && ti < 0)
            {
                if (!allowFix) { error = "运输不在可选列表：" + u.Name + " -> " + r.Transport; return accepted; }
                warnings.Add(u.Name + " 载具不合法，已回退默认载具");
            }
            if (ti < 0 && !u.WithoutTransport && u.Transports.Count > 0)
            {
                if (!allowFix) { error = "该单位必须选择运输：" + u.Name; return accepted; }
                ti = 0;
                warnings.Add(u.Name + " 缺少运输，已选择 " + u.Transports[0]);
            }
            if (ti < 0 && !u.WithoutTransport && u.Transports.Count == 0)
            {
                // No selectable transport exists: never reject a real deck/card because of it.
                warnings.Add(u.Name + " 没有可选运输，按自带机动处理");
            }

            Dictionary<string, object> c = new Dictionary<string, object>();
            c["cat"] = slot.Name;
            c["unitId"] = u.UnitId;
            c["unitName"] = u.Name;
            c["vet"] = vet;
            c["transportId"] = ti >= 0 ? u.TransportIds[ti] : null;
            c["transportName"] = ti >= 0 ? u.Transports[ti] : null;
            c["qty"] = VetQty(u, vet);
            c["unitPrice"] = u.UnitPrice;
            c["transportPrice"] = ti >= 0 ? u.TransportPrices[ti] : 0;
            accepted.Add(c);

            usedAP += cost;
            catIndex[slot.Name] = idx + 1;
            packCount[u.UnitId] = usedP + 1;
        }
        if (accepted.Count == 0) error = "没有通过严格校验的卡";
        return accepted;
    }

    // ================= test hooks =================

    public string DebugState()
    {
        return "webReady=" + pageReady + " failed=" + failed + " dirty=" + dirty +
            " view=" + lastView + " tab=" + lastTab + " deck=" + (lastDeckName ?? "-") +
            " div=" + (lastDivId ?? "-") + " cards=" + lastCardCount;
    }

    public string RequestDivisionForTest(string divId)
    {
        Dictionary<string, object> d = BuildDivisionData(divId);
        if (d == null) return "null";
        string raw = json.Serialize(d);
        Log("sendDivisionData " + divId + " json=" + raw.Length);
        PostRaw(raw);
        return "sent";
    }

    public string SavedDecksJsonForTest() { return json.Serialize(BuildSavedDecks()); }

    public void RestoreDraftForTest(Dictionary<string, object> draft)
    {
        if (draft == null) return;
        lastDraft = draft;
        lastDivId = Str(draft, "divId") ?? "";
        dirty = true;
        Post(Message("restoreDraft", "draft", draft));
        if (!string.IsNullOrEmpty(lastDivId)) SendDivisionData(lastDivId);
    }

    public bool WriteJpegForTest(string path, string base64)
    {
        try
        {
            byte[] bytes = Convert.FromBase64String(base64 ?? "");
            if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return false;
            File.WriteAllBytes(path, bytes);
            return File.Exists(path) && new FileInfo(path).Length == bytes.Length;
        }
        catch { return false; }
    }

    public Dictionary<string, object> SaveDeckForTest(Dictionary<string, object> deck)
    {
        string err;
        Dictionary<string, object> res = SaveDeckCore(deck, out err);
        if (res != null) return res;
        Dictionary<string, object> fail = Message("deckSaved");
        fail["ok"] = false; fail["error"] = err ?? "保存失败";
        return fail;
    }

    public Dictionary<string, object> DuplicateForTest(string path, string newName) { return DuplicateDeck(path, newName); }
    public Dictionary<string, object> DeleteForTest(string path) { return DeleteDeck(path); }

    public Dictionary<string, object> CopyImageForTest(string base64) { return CopyImage(base64); }
    public Dictionary<string, object> CopyTextForTest(string text, string label) { return CopyText(text, label); }

    public string DivisionsJsonForTest() { return json.Serialize(BuildDivisions()); }

    public Dictionary<string, object> ImportTextForTest(string text, string fileName)
    {
        return ImportDeckText(text, fileName);
    }

    public Dictionary<string, object> DecodeForTest(string code) { return DecodeDeck(code); }
    public Dictionary<string, object> EncodeForTest(Dictionary<string, object> deck) { return EncodeDeck(deck); }

    public static byte[] EmbeddedHtmlBytes()
    {
        using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(HtmlResource))
        {
            if (s == null) return null;
            using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }
    }

    public async System.Threading.Tasks.Task<string> EvaluateAsync(string script)
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return null;
        return await browser.CoreWebView2.ExecuteScriptAsync(script);
    }

    public async System.Threading.Tasks.Task<byte[]> CapturePreviewAsync()
    {
        if (!IsReady || browser == null || browser.CoreWebView2 == null) return null;
        using (MemoryStream stream = new MemoryStream())
        {
            await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            return stream.ToArray();
        }
    }

    [DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    public byte[] CaptureScreenPng()
    {
        try
        {
            if (!IsHandleCreated || Width <= 0 || Height <= 0) return null;
            Point origin = PointToScreen(Point.Empty);
            using (Bitmap bmp = new Bitmap(Width, Height))
            {
                using (Graphics g = Graphics.FromImage(bmp)) g.CopyFromScreen(origin, Point.Empty, new Size(Width, Height));
                using (MemoryStream stream = new MemoryStream()) { bmp.Save(stream, System.Drawing.Imaging.ImageFormat.Png); return stream.ToArray(); }
            }
        }
        catch { return null; }
    }

    public byte[] CaptureWindowPng()
    {
        if (!IsReady || browser == null || !browser.IsHandleCreated) return null;
        try
        {
            using (Bitmap bmp = new Bitmap(Math.Max(1, browser.Width), Math.Max(1, browser.Height)))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    PrintWindow(browser.Handle, hdc, 0);
                    g.ReleaseHdc(hdc);
                }
                using (MemoryStream stream = new MemoryStream()) { bmp.Save(stream, System.Drawing.Imaging.ImageFormat.Png); return stream.ToArray(); }
            }
        }
        catch { return null; }
    }

    public void ReloadForTest()
    {
        if (browser == null || browser.CoreWebView2 == null) return;
        pageReady = false;
        string html = ReadHtml();
        if (string.IsNullOrEmpty(html)) return;
        browser.CoreWebView2.NavigateToString(html);
    }

    // ================= lifecycle =================

    void RecoverBrowser(string reason)
    {
        if (disposed || failed) return;
        if (recoveryAttempts >= 2) { Fail(new InvalidOperationException("WebView2 browser failed repeatedly: " + reason)); return; }
        recoveryAttempts++;
        pageReady = false;
        try
        {
            if (browser != null) { Controls.Remove(browser); browser.Dispose(); browser = null; }
            browser = NewBrowser();
            Controls.Add(browser);
            initAttempts = 0;
            initStarted = true;
            BeginInitialize();
        }
        catch (Exception ex) { Fail(ex); }
    }

    async void BeginInitialize()
    {
        if (!(SynchronizationContext.Current is WindowsFormsSynchronizationContext))
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try
        {
            EmbeddedWebView.PrepareLoader();
            CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(
                "--disable-background-timer-throttling --disable-renderer-backgrounding --disable-backgrounding-occluded-windows --disable-features=CalculateNativeWinOcclusion");
            CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, EmbeddedWebView.UserDataFolder, options);
            await browser.EnsureCoreWebView2Async(env);
            if (disposed || IsDisposed) return;
            browser.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            browser.CoreWebView2.Settings.AreDevToolsEnabled = false;
            browser.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
            browser.CoreWebView2.Settings.IsStatusBarEnabled = false;
            browser.CoreWebView2.WebMessageReceived += OnWebMessage;
            browser.CoreWebView2.ProcessFailed += OnProcessFailed;
            MapHosts(browser.CoreWebView2);
            string html = ReadHtml();
            if (string.IsNullOrEmpty(html)) throw new InvalidOperationException("嵌入资源 deck.builder.view.html 缺失");
            browser.CoreWebView2.NavigateToString(html);
        }
        catch (Exception ex)
        {
            if (ex is COMException && initAttempts < 4 && !disposed)
            {
                initAttempts++;
                try
                {
                    retryTimer = new System.Windows.Forms.Timer();
                    retryTimer.Interval = 500;
                    retryTimer.Tick += delegate { retryTimer.Stop(); retryTimer.Dispose(); retryTimer = null; BeginInitialize(); };
                    retryTimer.Start();
                    return;
                }
                catch { }
            }
            Fail(ex);
        }
    }

    string ReadHtml()
    {
        byte[] b = EmbeddedHtmlBytes();
        return b == null ? null : Encoding.UTF8.GetString(b);
    }

    static void MapHosts(CoreWebView2 core)
    {
        try
        {
            string assets = Path.Combine(Application.StartupPath, "assets");
            if (Directory.Exists(assets))
                core.SetVirtualHostNameToFolderMapping("warnerd-assets.local", assets, CoreWebView2HostResourceAccessKind.Allow);
            string deckIcons = DeckUnitIcons.Root;
            if (!string.IsNullOrEmpty(deckIcons) && Directory.Exists(deckIcons))
                core.SetVirtualHostNameToFolderMapping("warnerd-deck-icons.local", deckIcons, CoreWebView2HostResourceAccessKind.Allow);
        }
        catch { }
    }

    void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
    {
        if (disposed || failed) return;
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Action a = delegate { RecoverBrowser("BrowserProcessExited"); };
            try { if (InvokeRequired) BeginInvoke(a); else a(); } catch { }
            return;
        }
        pageReady = false;
        recoveryAttempts++;
        if (recoveryAttempts > 2) { Fail(new InvalidOperationException("WebView2 process failed repeatedly: " + e.ProcessFailedKind)); return; }
        try
        {
            if (browser != null && browser.CoreWebView2 != null) browser.CoreWebView2.NavigateToString(ReadHtml());
        }
        catch (Exception ex) { Fail(ex); }
    }

    void Fail(Exception ex)
    {
        if (failed || disposed) return;
        failed = true;
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "deck-webview.log"), DateTime.Now + " " + ex + Environment.NewLine); } catch { }
        EventHandler h = FallbackNeeded;
        if (h != null)
        {
            try { if (InvokeRequired) BeginInvoke(h, new object[] { this, EventArgs.Empty }); else h(this, EventArgs.Empty); }
            catch { }
        }
    }

    protected override void Dispose(bool disposing)
    {
        disposed = true;
        if (disposing && browser != null)
        {
            try { browser.Dispose(); } catch { }
            browser = null;
            if (retryTimer != null) { try { retryTimer.Dispose(); } catch { } retryTimer = null; }
        }
        base.Dispose(disposing);
    }

    // ================= helpers =================

    void SendNow(Dictionary<string, object> message)
    {
        if (!IsReady) return;
        Post(message);
    }

    void Post(Dictionary<string, object> message)
    {
        try { PostRaw(json.Serialize(message)); } catch { }
    }

    void PostRaw(string raw)
    {
        if (browser == null || browser.CoreWebView2 == null || string.IsNullOrEmpty(raw)) return;
        try { browser.CoreWebView2.PostWebMessageAsJson(raw); }
        catch (Exception ex) { Log("post failed len=" + raw.Length + " " + ex.GetType().Name + ": " + ex.Message); }
    }

    void Raise(EventHandler<string> h, string value)
    {
        if (h == null) return;
        Action a = delegate { h(this, value); };
        try { if (InvokeRequired) BeginInvoke(a); else a(); } catch { }
    }

    static void Log(string msg)
    {
        try { File.AppendAllText(Path.Combine(Application.StartupPath, "deck-webview.log"), DateTime.Now + " " + msg + Environment.NewLine); } catch { }
    }

    static Dictionary<string, object> Message(string type) { Dictionary<string, object> m = new Dictionary<string, object>(); m["type"] = type; return m; }
    static Dictionary<string, object> Message(string type, string key, object value) { Dictionary<string, object> m = Message(type); m[key] = value; return m; }

    static Dictionary<string, object> AsDict(Dictionary<string, object> d, string key)
    {
        object v; return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
    }

    static List<object> AsList(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
        IList il = v as IList;
        if (il == null) return null;
        List<object> r = new List<object>();
        foreach (object o in il) r.Add(o);
        return r;
    }

    static string Str(Dictionary<string, object> d, string key)
    {
        object v; return d != null && d.TryGetValue(key, out v) && v != null ? Convert.ToString(v) : null;
    }

    static int IntVal(Dictionary<string, object> d, string key)
    {
        object v; int n;
        return d != null && d.TryGetValue(key, out v) && v != null && int.TryParse(Convert.ToString(v), out n) ? n : 0;
    }

    static bool BoolVal(Dictionary<string, object> d, string key)
    {
        object v;
        if (d == null || !d.TryGetValue(key, out v) || v == null) return false;
        if (v is bool) return (bool)v;
        bool b;
        return bool.TryParse(Convert.ToString(v), out b) && b;
    }

    static double Dub(string s)
    {
        double v;
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0;
    }

    static double ArmorDub(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        int colon = s.IndexOf(':');
        if (colon >= 0) s = s.Substring(colon + 1);
        return Dub(s);
    }

    static bool Bool(string s) { return string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) || s == "1"; }

    public void SendSaveFailureForTest(string error)
    {
        Dictionary<string, object> m = Message("deckSaved");
        m["ok"] = false; m["error"] = error;
        Post(m);
    }

    public string SendAndGetDraftForTest(string cardsJson)
    {
        return lastDraftSerialized;
    }
}

/// <summary>师团组卡专用：独立外置 WARNO 官方单位卡片图目录解析器（不混用单位详情页高清立绘）。</summary>
static class DeckUnitIcons
{
    static readonly Dictionary<string, string> files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    static string root = "";
    static bool loaded;

    public static string Root { get { EnsureLoaded(); return root; } }

    static void EnsureLoaded()
    {
        if (loaded) return;
        loaded = true;
        root = ResolveRoot();
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) { root = ""; return; }
        try
        {
            foreach (string p in Directory.GetFiles(root, "*.png", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(p);
                if (string.IsNullOrEmpty(name) || name.StartsWith("_", StringComparison.Ordinal)) continue;
                if (!files.ContainsKey(name)) files[name] = name;
            }
        }
        catch { }
        try
        {
            string aliasPath = Path.Combine(root, "_aliases.json");
            if (File.Exists(aliasPath))
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> raw = ser.DeserializeObject(File.ReadAllText(aliasPath, Encoding.UTF8)) as Dictionary<string, object>;
                if (raw != null)
                    foreach (KeyValuePair<string, object> kv in raw)
                        if (!string.IsNullOrEmpty(kv.Key) && kv.Value != null)
                            aliases[kv.Key] = Convert.ToString(kv.Value);
            }
        }
        catch { }
    }

    static string ResolveRoot()
    {
        try
        {
            string cfgPath = Path.Combine(Application.StartupPath, "data", "deck-unit-icons.json");
            if (File.Exists(cfgPath))
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> cfg = ser.DeserializeObject(File.ReadAllText(cfgPath, Encoding.UTF8)) as Dictionary<string, object>;
                object r;
                if (cfg != null && cfg.TryGetValue("root", out r))
                {
                    string custom = Convert.ToString(r);
                    if (!string.IsNullOrEmpty(custom) && Directory.Exists(custom)) return custom;
                }
            }
        }
        catch { }
        try
        {
            string cur = Application.StartupPath;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
            {
                string cand = Path.Combine(cur, "unit-icons");
                if (Directory.Exists(cand)) return cand;
                DirectoryInfo parent = Directory.GetParent(cur);
                if (parent == null) break;
                cur = parent.FullName;
            }
        }
        catch { }
        return "";
    }

    public static string ResolveFileName(string unitId)
    {
        EnsureLoaded();
        if (string.IsNullOrEmpty(unitId) || files.Count == 0) return null;
        string bare = unitId.StartsWith("Unit_", StringComparison.OrdinalIgnoreCase) ? unitId.Substring(5) : unitId;
        string target;
        string actual;
        if (aliases.TryGetValue(bare, out target) && !string.IsNullOrEmpty(target) && files.TryGetValue(target, out actual))
            return actual;
        if (aliases.TryGetValue(unitId, out target) && !string.IsNullOrEmpty(target) && files.TryGetValue(target, out actual))
            return actual;
        if (files.TryGetValue(bare + ".png", out actual)) return actual;
        if (files.TryGetValue(unitId + ".png", out actual)) return actual;
        return null;
    }
}
