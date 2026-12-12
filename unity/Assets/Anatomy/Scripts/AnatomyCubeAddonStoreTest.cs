#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// The add-on through the store, in the editor, with the platform's answers FAKED (0.2.62, AnatomyCubeAddonStore). Editor only:
    /// this whole file, FakeIap and the store-mode switch s_IapStoreModeTest are under UNITY_EDITOR, so no device build has them.
    /// Run at the end of the module self-test (-cellModuleTest), with Meta's obb folder stood in for by a scratch folder:
    ///  (h1) store build, not owned: the card says BUY ADD-ON &lt;the store's price&gt;, the buttons say so, the file picker is
    ///       hidden from the words and refuses; every add-on film stays locked;
    ///  (h2) pressing it asks Meta's checkout for exactly cell.mechanisms; cancelled = one line "cancelled, nothing was charged",
    ///       a store error = one line; nothing downloaded, still locked;
    ///  (h3) THE GATE: the add-on file is on the headset (in the obb folder) but not owned: the scan holds it, nothing mounts, the
    ///       films stay locked;
    ///  (h4) owned (bought elsewhere) but not downloaded: the card says so, pressing asks for the download of the add-on's asset,
    ///       the card shows DOWNLOADING n %, then the store's file is mounted and the films unlock; no checkout;
    ///  (h5) owned and downloaded, offline: purchases fail, the durable cache says owned, the file mounts at start with no press;
    ///  (h6) not owned, file on the headset: checkout succeeds, the held file mounts without a download;
    ///  (h7) no platform: the card says STORE NOT REACHABLE in one line, a press does nothing but say so, Krebs is still open.
    /// -cellStoreGateBite: (h3) runs with store mode OFF (a build without the gate), so the file mounts and (h3) must FAIL.
    /// </summary>
    public partial class AnatomyCubeSection
    {
        internal sealed class FakeIap : IIapBackend
        {
            readonly MonoBehaviour m_Host;
            public FakeIap(MonoBehaviour host) { m_Host = host; }
            public string Name => "Meta store (FAKED for the editor self-test)";
            public string InitError, PurchasesError, CacheError, CheckoutError, DownloadError, PriceText = "EUR 6.99";
            public bool Owned, CacheOwned, CheckoutCancel;
            public IapAsset Asset; public string Source;   // the asset the store lists; the file a download copies from
            public readonly List<string> Checkouts = new List<string>();
            public readonly List<ulong> Downloads = new List<ulong>();
            Action<ulong, long, long, bool> m_Update;
            IEnumerator Later(int frames, Action a) { for (int i = 0; i < frames; i++) yield return null; a(); }
            public void Init(Action<string> done) => done(InitError);
            public void Purchases(bool cache, Action<string, List<string>> done)
            {
                string err = cache ? CacheError : PurchasesError; bool own = cache ? CacheOwned : Owned;
                done(err, err != null ? null : own ? new List<string> { "some.other.sku", CellAddonSku } : new List<string> { "some.other.sku" });
            }
            public void Price(string sku, Action<string, string> done) => done(null, sku == CellAddonSku ? PriceText : null);
            public void Checkout(string sku, Action<string, bool> done)
            {
                Checkouts.Add(sku);
                m_Host.StartCoroutine(Later(4, () =>
                {
                    if (CheckoutCancel) done("User canceled the purchase", true);
                    else if (CheckoutError != null) done(CheckoutError, false);
                    else { Owned = true; done(null, false); }
                }));
            }
            public void Assets(Action<string, List<IapAsset>> done)
            {
                var l = new List<IapAsset> { new IapAsset { Id = 7, Path = "/sdcard/Android/obb/x/language.pack", Status = "installed", Iap = "free" } };
                if (Asset != null) l.Add(new IapAsset { Id = Asset.Id, Path = Asset.Path, Status = Asset.Status, Iap = Owned ? "entitled" : "not-entitled", Meta = Asset.Meta });
                done(null, l);
            }
            public void Download(ulong id, Action<string, string> done)
            {
                Downloads.Add(id);
                if (DownloadError != null || Asset == null || id != Asset.Id) { done(DownloadError ?? "no such asset", null); return; }
                done(null, Asset.Path);
                m_Host.StartCoroutine(Copy());
            }
            IEnumerator Copy()   // the store's download, in 8 MB steps with its update notifications
            {
                Asset.Status = "in-progress";
                long total; using (var s = File.OpenRead(Source)) total = s.Length;
                var buf = new byte[8 << 20]; long got = 0;
                using (var src = File.OpenRead(Source))
                using (var dst = new FileStream(Asset.Path, FileMode.Create, FileAccess.Write))
                    for (int n; (n = src.Read(buf, 0, buf.Length)) > 0;) { dst.Write(buf, 0, n); got += n; m_Update?.Invoke(Asset.Id, got, total, false); yield return null; }
                Asset.Status = "installed";
                m_Update?.Invoke(Asset.Id, total, total, true);
            }
            public void Listen(Action<ulong, long, long, bool> update) => m_Update = update;
        }

        void IapResetForTest()
        {
            foreach (var pack in s_IapPacks.Values)
            {
                pack.Known = false; pack.Owned = false; pack.OwnedFrom = ""; pack.Price = "";
                pack.Asset = null; pack.Held = null; pack.Message = null;
            }
            s_IapActive = null; IapError = null;
            IapBusy = false; IapCheckingOut = false; IapDownloading = false; IapGot = 0; IapTotal = 0;
            s_IapListening = false; s_AddonRefusal = null; m_ModuleNoticeUntil = 0f;
            IapChanged();
        }

        IEnumerator CellStoreChecks(string prefix, string good, string dataRoot, Camera cam)
        {
            Debug.Log("[CubeSelfTest] ---- ADD-ON THROUGH THE STORE (platform answers faked) ----");
            IEnumerator Frames(int n) { for (int i = 0; i < n; i++) yield return null; }
            string Plain(string x) => System.Text.RegularExpressions.Regex.Replace(x ?? "", "<[^>]+>", "");
            bool gateBite = HasArg("-cellStoreGateBite");
            int all = CellListed.Length - 1;
            string obb = Path.GetFullPath(prefix + "-store-obb"), obbFile = Path.Combine(obb, "cell.mechanisms.acm");
            try { if (Directory.Exists(obb)) Directory.Delete(obb, true); Directory.CreateDirectory(obb); } catch (Exception e) { Debug.Log("[CubeSelfTest] NOTE store: scratch obb folder: " + e.Message); }
            var fake = new FakeIap(this) { Source = good, Asset = new IapAsset { Id = 4242, Path = obbFile, Status = "available", Meta = "" } };
            var keepIap = s_Iap;
            s_Iap = fake; s_ModuleFoldersTest = new List<string> { obb }; s_IapStoreModeTest = true;
            void Fresh() { ModulesUnmountForTest(); IapResetForTest(); }
            // the ? page shown as on the wrist, for the card's pictures
            var keepPos = cam.transform.position; var keepRot = cam.transform.rotation; float keepFov = cam.fieldOfView;
            bool menuWas = m_HandMenu.gameObject.activeSelf;
            m_HandPreview = true; m_HandMenu.gameObject.SetActive(true); SetHandPage(HandHelp);
            var ht = m_HandMenu.transform; ht.position = keepPos + new Vector3(0f, 0.2f, -3f); ht.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);
            void CardShot(string state)
            {
                Vector3 card = m_AddonCover != null ? m_AddonCover.transform.position + ht.right * 0.035f + Vector3.down * 0.03f : ht.position;
                cam.fieldOfView = 40f; cam.transform.position = card - ht.forward * 0.36f + Vector3.up * 0.05f;
                cam.transform.rotation = Quaternion.LookRotation(card - cam.transform.position, Vector3.up);
                var rt = new RenderTexture(1200, 900, 24) { antiAliasing = 4 };
                cam.aspect = 1200f / 900f; cam.targetTexture = rt; cam.Render();
                var prev = RenderTexture.active; RenderTexture.active = rt;
                var t = new Texture2D(1200, 900, TextureFormat.RGB24, false); t.ReadPixels(new Rect(0, 0, 1200, 900), 0, 0); t.Apply();
                RenderTexture.active = prev; cam.targetTexture = null; rt.Release(); cam.ResetAspect();
                File.WriteAllBytes($"{prefix}-modules-store-card-{state}.png", t.EncodeToPNG()); Destroy(t);
            }
            string Card() => Plain(AddonCardStateShown);
            IEnumerator Press(List<string> seen)
            {
                m_Notice = ""; bool picked = false;
                m_AddonCardButton?.Click();
                float u = Time.realtimeSinceStartup + 600f;
                yield return null;
                while ((IapBusy || ModuleBusy) && Time.realtimeSinceStartup < u)
                {
                    if (ModulePicking) picked = true;
                    string k = Card(); if (seen != null && (seen.Count == 0 || seen[seen.Count - 1] != k)) seen.Add(k);
                    if (seen != null && k.StartsWith("DOWNLOADING") && !File.Exists($"{prefix}-modules-store-card-downloading.png") && IapPercent() >= 30) CardShot("downloading");
                    yield return null;
                }
                if (picked) seen?.Add("FILE PICKER OPENED");
                yield return Frames(4);
            }
            CubeModule Mounted() => CellAddonMounted();

            // (h1) not owned
            Fresh(); yield return IapRefresh(); yield return Frames(6);
            {
                string card = Card(), label = AddonActionLabel();
                string cellTip = m_CellAddonFile != null ? m_CellAddonFile.Tip : "";
                ModulePickStart(); bool pickerRefused = !ModulePicking && m_Notice.Contains("only in development builds");
                CardShot("buy");
                Check(IapKnown && !IapOwned && card.StartsWith("BUY ADD-ON") && card.Contains("EUR 6.99") && label == "BUY ADD-ON EUR 6.99" && Mounted() == null && CellLockedCount() == all
                      && cellTip == AddonStoreTip && AddonHowTo == AddonHowToStore && !AddonHowTo.Contains("file picker") && pickerRefused,
                    $"store (h1): store build, not owned: the card says '{card}', the buttons '{label}' (the store's price), {CellLockedCount()} films locked; the file picker is out of the words and refuses ({pickerRefused}: '{m_Notice}'); picture {prefix}-modules-store-card-buy.png");
                // 0.2.63: the GET ADD-ON buttons where a locked film is met (the prompt card, the CELLULAR bar, the map's pill) say the same, as GET
                string get = AddonGetLabel();
                Check(get == "GET ADD-ON EUR 6.99", $"store (h1): the GET ADD-ON buttons (prompt card, CELLULAR bar, body map pill) say '{get}' (the store's price)");
            }
            // (h2) press: checkout for cell.mechanisms; cancelled, then a store error: one line each, nothing downloaded
            {
                fake.CheckoutCancel = true; var seen = new List<string>();
                yield return Press(seen);
                string cancelled = Card();
                fake.CheckoutCancel = false; fake.CheckoutError = "Network error: the store could not be reached";
                yield return Press(null);
                string failed = Card(); fake.CheckoutError = null;
                Check(fake.Checkouts.Count == 2 && fake.Checkouts.TrueForAll(x => x == "cell.mechanisms") && seen.Exists(x => x.StartsWith("CHECKOUT OPEN")) && !seen.Contains("FILE PICKER OPENED")
                      && cancelled.Contains("purchase cancelled: nothing was charged") && cancelled.StartsWith("BUY ADD-ON") && failed.Contains("did not go through") && failed.Contains("Network error")
                      && cancelled.IndexOf('\n') < 0 && failed.IndexOf('\n') < 0 && fake.Downloads.Count == 0 && Mounted() == null && CellLockedCount() == all,
                    $"store (h2): pressing BUY asks Meta's checkout for [{string.Join(", ", fake.Checkouts)}] (card went '{string.Join("' > '", seen)}'); cancelled: '{cancelled}'; store error: '{failed}'; {fake.Downloads.Count} downloads, {CellLockedCount()} locked");
            }
            // (h3) THE GATE: the file is in the obb folder, the viewer does not own the add-on
            {
                try { File.Copy(good, obbFile, true); } catch (Exception e) { Debug.Log("[CubeSelfTest] NOTE store (h3): copy: " + e.Message); }
                fake.Asset.Status = "installed";
                if (gateBite) { s_IapStoreModeTest = false; Debug.Log("[CubeSelfTest] NOTE store (h3): -cellStoreGateBite - store mode OFF (no gate), so the file mounts and (h3) must FAIL"); }
                yield return ModulesRun(IapMountFolders(), dataRoot); yield return Frames(4);
                var loaded = new List<string>(); foreach (var id in CellListed) if (id != CellKrebs) { CellChoose(id); if (m_CellLoading || CellularActive) loaded.Add(id); }
                if (CellularActive) StopCellular();
                bool held = IapHeld == obbFile && ModuleNotes.Count > 0 && ModuleNotes[ModuleNotes.Count - 1].Contains("held, not mounted") && ModuleNotes[ModuleNotes.Count - 1].Contains("not bought");
                Check(File.Exists(obbFile) && Mounted() == null && held && CellLockedCount() == all && loaded.Count == 0 && !ModuleHas("cellular/glycolysis/film.json"),
                    $"store (h3): release mode, the add-on file present ({obbFile}) but cell.mechanisms NOT owned: {(Mounted() == null ? "nothing mounted" : "MOUNTED " + Mounted().Source)}; held: {held} ('{(ModuleNotes.Count > 0 ? ModuleNotes[ModuleNotes.Count - 1] : "")}'); {CellLockedCount()} of {all} films locked; pressing them loaded {loaded.Count}");
                s_IapStoreModeTest = true;
                try { File.Delete(obbFile); } catch (Exception) { }
                fake.Asset.Status = "available";
            }
            // (h4) owned (bought elsewhere), not downloaded: download requested, progress, mounted from the store's file
            {
                Fresh(); fake.Owned = true; int co = fake.Checkouts.Count;
                yield return IapRefresh(); yield return Frames(4);
                string card0 = Card(), label0 = AddonActionLabel();
                var seen = new List<string>();
                yield return Press(seen);
                var m = Mounted(); string card1 = Card();
                bool fromStore = m != null && m.Source == obbFile;
                var pct = new List<int>(); foreach (var k in seen) { var mm = System.Text.RegularExpressions.Regex.Match(k, "^DOWNLOADING ([0-9]+) %"); if (mm.Success) pct.Add(int.Parse(mm.Groups[1].Value)); }
                bool between = pct.Exists(x => x > 0 && x < 100);
                var still = new List<string>(); foreach (var id in CellListed) if (CellLocked(id)) still.Add(id);
                CardShot("installed");
                Check(card0.StartsWith("OWNED  -  NOT DOWNLOADED") && label0 == "DOWNLOAD ADD-ON" && fake.Downloads.Count == 1 && fake.Downloads[0] == 4242 && fake.Checkouts.Count == co
                      && between && fromStore && card1.StartsWith("INSTALLED v1") && still.Count == 0 && ModuleHas("cellular/glycolysis/film.json") && !seen.Contains("FILE PICKER OPENED"),
                    $"store (h4): owned, not downloaded: card '{card0}', button '{label0}'; the press asked for download [{string.Join(", ", fake.Downloads)}] (no checkout: {fake.Checkouts.Count == co}); "
                    + $"progress {pct.Count} steps ({(pct.Count > 0 ? pct[0] + " .. " + pct[pct.Count - 1] : "none")} %); mounted from the store's file: {fromStore} ({m?.Source ?? "NOT mounted"}); card now '{card1}'; still locked: {still.Count}; pictures {prefix}-modules-store-card-downloading.png, -store-card-installed.png");
            }
            // (h5) owned + downloaded, offline: the durable cache, mounted at start with no press
            {
                Fresh(); fake.Owned = false; fake.PurchasesError = "network unreachable"; fake.CacheOwned = true; int dl = fake.Downloads.Count, co = fake.Checkouts.Count;
                yield return IapRefresh(); yield return Frames(4);
                var m = Mounted();
                Check(m != null && m.Source == obbFile && IapOwnedFrom == "durable cache" && fake.Downloads.Count == dl && fake.Checkouts.Count == co && CellLockedCount() == 0 && Card().StartsWith("INSTALLED v1"),
                    $"store (h5): owned + downloaded, offline (purchases: '{fake.PurchasesError}'): ownership from the {IapOwnedFrom}, mounted at start without a press from {m?.Source ?? "NOTHING"}; {CellLockedCount()} locked; card '{Card()}'");
                fake.PurchasesError = null; fake.CacheOwned = false;
            }
            // (h6) not owned, the file already on the headset: the checkout succeeds and the held file mounts, no download
            {
                Fresh(); fake.Owned = false; int dl = fake.Downloads.Count;
                yield return IapRefresh(); yield return ModulesRun(IapMountFolders(), dataRoot);
                bool heldBefore = IapHeld != null && Mounted() == null;
                yield return Press(null);
                var m = Mounted();
                Check(heldBefore && fake.Checkouts.Count >= 3 && fake.Checkouts[fake.Checkouts.Count - 1] == "cell.mechanisms" && IapOwnedFrom == "checkout" && m != null && m.Source == obbFile && fake.Downloads.Count == dl && CellLockedCount() == 0,
                    $"store (h6): not owned with the file on the headset (held: {heldBefore}): the checkout bought it and the held file mounted ({m?.Source ?? "NOT mounted"}) with no download ({fake.Downloads.Count - dl}); '{Card()}'");
            }
            // (h7) no platform: one line, nothing breaks, Krebs still open
            {
                Fresh(); fake.InitError = "platform not initialised"; int co = fake.Checkouts.Count;
                yield return IapRefresh(); yield return Frames(4);
                string card = Card(), label = AddonActionLabel(); bool threw = false;
                try { AddonInstallPressed(); } catch (Exception) { threw = true; }
                float u = Time.realtimeSinceStartup + 30f; while (IapBusy && Time.realtimeSinceStartup < u) yield return null;
                string after = Card(), say = Plain(m_Notice);
                s_Iap = null; IapResetForTest(); yield return IapRefresh(); string none = Card();
                CardShot("no-store");
                Check(card.StartsWith("STORE NOT REACHABLE") && card.Contains("platform not initialised") && card.IndexOf('\n') < 0 && label == "TRY THE STORE AGAIN" && !threw && fake.Checkouts.Count == co
                      && say.Contains("Free films still work") && none.Contains("not available in this build") && !CellLocked(CellKrebs) && Mounted() == null && CellLockedCount() == all,
                    $"store (h7): no platform: card '{card}', button '{label}'; the press threw nothing ({!threw}), asked no checkout, said '{say}'; with no store at all: '{none}'; Krebs open: {!CellLocked(CellKrebs)}; picture {prefix}-modules-store-card-no-store.png");
            }
            // back to the editor's own way (development: no store)
            s_IapStoreModeTest = null; s_Iap = keepIap; s_ModuleFoldersTest = null; IapResetForTest(); ModulesUnmountForTest();
            m_HandPreview = false; m_HandMenu.gameObject.SetActive(menuWas); SetHandPage(HandLens);
            cam.transform.SetPositionAndRotation(keepPos, keepRot); cam.fieldOfView = keepFov;
            try { Directory.Delete(obb, true); } catch (Exception) { }
            Debug.Log($"[CubeSelfTest] ADD-ON STORE done, failures so far {SelfTestFailures}");
        }
    }
}
#endif
