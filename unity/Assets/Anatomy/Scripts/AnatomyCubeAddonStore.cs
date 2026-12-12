using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Anatomy
{
    /// <summary>
    /// Meta store builds check purchases and download the asset attached to each cellular pack.
    /// The private player uses the local picker. All mounts pass through the common module gate.
    /// </summary>
    public partial class AnatomyCubeSection
    {
#if ANATOMY_CUBE_DEV
        /// <summary>A development APK (ServerBuild -cubeDevBuild): the file picker, no store, no ownership gate.</summary>
        public const bool CubeDevBuild = true;
#else
        public const bool CubeDevBuild = false;
#endif
#if UNITY_EDITOR
        /// <summary>Editor self-test only: true = behave as a store build (null = the editor's own way: development).</summary>
        internal static bool? s_IapStoreModeTest;
#endif
        /// <summary>The add-on is bought, downloaded and gated through the Meta store (a store APK); false = development
        /// (the editor, a -cubeDevBuild APK): the file picker and no gate.</summary>
        public static bool AddonStoreMode
        {
            get
            {
#if UNITY_EDITOR
                return s_IapStoreModeTest ?? false;
#elif ANATOMY_CUBE_META_STORE
                return true;
#else
                return false;
#endif
            }
        }

        public sealed class IapAsset { public ulong Id; public string Path = "", Status = "", Iap = "", Meta = ""; }
        /// <summary>The store's answers, one call each; every callback once, on the main thread; err null = fine.</summary>
        internal interface IIapBackend
        {
            string Name { get; }
            void Init(Action<string> done);
            void Purchases(bool durableCache, Action<string, List<string>> done);
            void Price(string sku, Action<string, string> done);
            /// <summary>err null = bought; else cancelled says whether the viewer closed the checkout.</summary>
            void Checkout(string sku, Action<string, bool> done);
            void Assets(Action<string, List<IapAsset>> done);
            /// <summary>Starts the download: err, and the path the file goes to.</summary>
            void Download(ulong id, Action<string, string> done);
            /// <summary>Download progress: asset id, bytes so far, bytes in all, completed.</summary>
            void Listen(Action<ulong, long, long, bool> update);
        }

        static IIapBackend s_Iap; static bool s_IapStarted, s_IapListening;
        sealed class IapPack
        {
            public readonly string Sku;
            public bool Known, Owned;
            public string OwnedFrom = "", Price = "", Held, Message;
            public IapAsset Asset;
            public bool Installed => Asset != null && Asset.Status == "installed";
            public int LabelKey = int.MinValue;
            public string Label;
            public IapPack(string sku) { Sku = sku; }
        }
        static readonly Dictionary<string, IapPack> s_IapPacks = new Dictionary<string, IapPack>
        {
            { CellAddonSku, new IapPack(CellAddonSku) }, { NerveMuscleSku, new IapPack(NerveMuscleSku) },
            { InsulinGlucoseSku, new IapPack(InsulinGlucoseSku) }, { DnaReplicationSku, new IapPack(DnaReplicationSku) }
        };
        static IapPack MainPack => s_IapPacks[CellAddonSku];
        static IapPack s_IapActive;
        public static bool IapKnown => MainPack.Known;
        public static bool IapOwned => MainPack.Owned;
        public static string IapOwnedFrom => MainPack.OwnedFrom;
        public static string IapPrice => MainPack.Price;
        /// <summary>The store could not be asked at all (no platform, not started): one line; null = fine.</summary>
        public static string IapError { get; private set; }
        /// <summary>The last thing the store did that the viewer should read (cancelled, failed download ...); one line.</summary>
        public static string IapMessage => MainPack.Message;
        public static bool IapBusy { get; private set; }
        public static bool IapCheckingOut { get; private set; }
        public static bool IapDownloading { get; private set; }
        public static long IapGot { get; private set; }
        public static long IapTotal { get; private set; }
        /// <summary>Moves every time anything above changes (the card rebuilds its lines then).</summary>
        public static int IapStamp { get; private set; }
        public static IapAsset IapAddonAsset => MainPack.Asset;
        /// <summary>The module file found but not mounted for want of ownership (its path), null = none.</summary>
        public static string IapHeld => MainPack.Held;
        static ulong s_IapDlId; static bool s_IapDlDone; static float s_IapDlLast;
        const float IapTimeout = 15f, IapStall = 120f;

        static void IapChanged() => IapStamp++;
        static string IapAscii(string s) => AnatomyLibrary.Ascii(string.IsNullOrEmpty(s) ? "no message" : s.Replace('\n', ' '), 110);
        void IapSay(IapPack pack, string text, bool warn)
        {
            pack.Message = text; IapChanged();
            ModuleNotify("ADD-ON " + ModuleTitleForSku(pack.Sku) + ": " + text, warn, pack.Sku);
            if (warn) Debug.LogWarning("[Store] " + text); else Debug.Log("[Store] " + text);
        }

        /// <summary>Why a module of this sku may not mount now (null = it may): in a store build cell.mechanisms needs the
        /// viewer to own it. The one gate; ModulesRun asks it before unpacking.</summary>
        static string AddonGate(string sku)
        {
            if (!AddonStoreMode) return null;
            if (!s_IapPacks.TryGetValue(sku, out var pack)) return "this module is not distributed in the Meta store";
            if (pack.Owned) return null;
            return pack.Known ? sku + " is not bought on this Meta account" : "the Meta store has not confirmed that " + sku + " is bought";
        }
        void ModuleHold(CubeModule m, string why)
        {
            if (s_IapPacks.TryGetValue(m.Sku, out var pack)) pack.Held = m.Source;
            IapChanged();
            ModuleNote($"{Path.GetFileName(m.Source)} held, not mounted: {why}");
        }

        static IIapBackend IapMake()
        {
#if ANATOMY_CUBE_PLATFORM
            if (!Application.isEditor) return new MetaIap();
#endif
            return null;
        }

        sealed class IapWait { public bool Done; public string Err; public object A; public bool B; }
        IEnumerator IapAwait(IapWait w, string what)
        {
            float end = Time.realtimeSinceStartup + IapTimeout;
            while (!w.Done && Time.realtimeSinceStartup < end) yield return null;
            if (!w.Done) { w.Done = true; w.Err = $"no answer from the Meta store in {IapTimeout:0} s ({what})"; }
        }
        static Action<string> Into(IapWait w) => e => { if (w.Done) return; w.Err = e; w.Done = true; };
        static Action<string, T> Into<T>(IapWait w) => (e, a) => { if (w.Done) return; w.Err = e; w.A = a; w.Done = true; };

        /// <summary>At start (store builds): after the app's entitlement, ask the store and mount what is owned and on the headset.</summary>
        IEnumerator IapStart()
        {
            if (IncludedFilmsBuild || !AddonStoreMode || s_IapStarted) yield break;
            s_IapStarted = true;
            if (s_Iap == null) s_Iap = IapMake();
            float until = Time.realtimeSinceStartup + 30f;
            while (!EntitlementDone && Time.realtimeSinceStartup < until) yield return null;
            while (IapBusy) yield return null;
            IapBusy = true;
            yield return IapRefresh();
            IapBusy = false; IapChanged();
        }

        /// <summary>Asks the store: platform, purchases (then the durable cache), price, asset files; then mounts what may.</summary>
        IEnumerator IapRefresh()
        {
            if (s_Iap == null)
            {
                IapError = "the Meta store is not available in this build"; IapChanged();
                Debug.LogWarning("[Store] " + IapError + ": the add-on stays locked; free films work");
                yield break;
            }
            // 1. the platform
            var w = new IapWait(); try { s_Iap.Init(Into(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
            yield return IapAwait(w, "start");
            if (w.Err != null)
            {
                IapError = "the Meta store did not start (" + IapAscii(w.Err) + ")"; IapChanged();
                Debug.LogWarning("[Store] " + IapError);
                yield break;
            }
            if (!s_IapListening)
            {
                try { s_Iap.Listen(IapOnUpdate); s_IapListening = true; } catch (Exception e) { Debug.LogWarning("[Store] download updates not available: " + e.Message); }
            }
            // 2. purchases, then the durable cache (offline)
            w = new IapWait(); try { s_Iap.Purchases(false, Into<List<string>>(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
            yield return IapAwait(w, "purchases");
            string from = "purchases";
            if (w.Err != null)
            {
                Debug.Log("[Store] purchases not answered (" + IapAscii(w.Err) + "): asking the device's durable cache");
                string first = w.Err;
                w = new IapWait(); try { s_Iap.Purchases(true, Into<List<string>>(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
                yield return IapAwait(w, "purchase cache");
                from = "durable cache";
                if (w.Err != null && !IapKnown)
                {
                    IapError = "your purchases could not be checked (no network?): " + IapAscii(first); IapChanged();
                    Debug.LogWarning("[Store] " + IapError + "; cache: " + IapAscii(w.Err));
                }
            }
            if (w.Err == null)
            {
                var purchases = w.A as List<string>;
                foreach (var pack in s_IapPacks.Values)
                {
                    bool listed = purchases != null && purchases.Contains(pack.Sku);
                    if (listed || pack.OwnedFrom != "checkout")
                    {
                        pack.Owned = listed;
                        pack.OwnedFrom = listed ? from : "";
                    }
                    pack.Known = true;
                }
                IapError = null; IapChanged();
            }
            yield return IapRefreshAssets();
            foreach (var pack in s_IapPacks.Values)
            {
                if (pack.Owned && (pack.Installed || pack.Held != null))
                {
                    yield return ModulesRun(IapMountFolders(), ModulesData());
                    break;
                }
            }
            foreach (var pack in s_IapPacks.Values)
            {
                w = new IapWait();
                try { s_Iap.Price(pack.Sku, Into<string>(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
                yield return IapAwait(w, "price");
                if (w.Err == null && w.A is string price) { pack.Price = AnatomyLibrary.Ascii(price, 24); IapChanged(); }
            }
        }

        IEnumerator IapRefreshAssets()
        {
            var w = new IapWait(); try { s_Iap.Assets(Into<List<IapAsset>>(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
            yield return IapAwait(w, "asset files");
            if (w.Err != null) { Debug.Log("[Store] asset files not answered (" + IapAscii(w.Err) + "): the obb folder is scanned as it is"); yield break; }
            var list = w.A as List<IapAsset> ?? new List<IapAsset>();
            foreach (var pack in s_IapPacks.Values)
            {
                pack.Asset = IapPickAsset(list, pack.Sku);
                if (!pack.Known && pack.Asset?.Iap == "entitled" && IapAssetSku(pack.Asset) == pack.Sku)
                {
                    pack.Known = true; pack.Owned = true; pack.OwnedFrom = "asset file";
                }
            }
            IapChanged();
        }

        static string IapAssetSku(IapAsset asset)
        {
            string metadata = asset.Meta?.Trim();
            if (!string.IsNullOrEmpty(metadata))
            {
                if (metadata.StartsWith("{"))
                {
                    try { metadata = CellJson.Str(CellJson.Get(CellJson.Parse(metadata), "sku")); }
                    catch (Exception) { return null; }
                }
                if (!string.IsNullOrEmpty(metadata)) return metadata;
            }
            string name = Path.GetFileName(asset.Path ?? "");
            foreach (var sku in s_IapPacks.Keys)
                if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(?:^|[-_])" +
                    System.Text.RegularExpressions.Regex.Escape(sku) + @"(?:[-_]v?[0-9]+)?\.acm$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) return sku;
            return null;
        }

        static IapAsset IapPickAsset(List<IapAsset> list, string sku)
        {
            IapAsset only = null; int count = 0;
            foreach (var asset in list)
            {
                string identified = IapAssetSku(asset);
                if (identified == sku) return asset;
                if ((asset.Path ?? "").EndsWith(".acm", StringComparison.OrdinalIgnoreCase))
                {
                    count++;
                    if (identified == null && !(asset.Path ?? "").Contains("cell.")) only = asset;
                }
            }
            // Older versions used a single unnamed ACM. Never use it to establish entitlement.
            return sku == CellAddonSku && count == 1 ? only : null;
        }

        static List<string> IapMountFolders()
        {
            var folders = ModuleFolders();
            foreach (var pack in s_IapPacks.Values)
            {
                if (pack.Installed && !string.IsNullOrEmpty(pack.Asset.Path)) folders.Add(pack.Asset.Path);
                if (pack.Held != null && !folders.Contains(pack.Held)) folders.Add(pack.Held);
            }
            return folders;
        }
        IEnumerator IapMount(IapPack pack)
        {
            var folders = IapMountFolders();
            pack.Held = null; IapChanged();
            yield return ModulesRun(folders, ModulesData());
            IapChanged();
            if (CellAddonMounted(pack.Sku) == null && (pack != MainPack || s_AddonRefusal == null) && pack.Held == null)
                IapSay(pack, "could not install this add-on. Check the downloaded file and available storage, then try again", true);
        }

        void IapOnUpdate(ulong id, long got, long total, bool done)
        {
            if (!IapDownloading || (s_IapDlId != 0 && id != 0 && id != s_IapDlId)) return;
            IapGot = got; if (total > 0) IapTotal = total; s_IapDlLast = Time.realtimeSinceStartup;
            if (done) s_IapDlDone = true;
            IapChanged();
        }

        /// <summary>The button's action in a store build: buy, download, mount, in that order, as far as it gets.</summary>
        IEnumerator IapPressed(IapPack pack)
        {
            if (IapBusy || ModuleBusy) { ModuleNotify(IapDownloading ? $"ADD-ON: downloading {IapPercent()} % ..." : ModuleBusy ? ModuleStatus : "ADD-ON: the store is busy ...", false); yield break; }
            if (CellAddonMounted(pack.Sku) != null) { ModuleNotify($"ADD-ON {ModuleTitleForSku(pack.Sku)} is installed: nothing to do", false); yield break; }
            s_IapActive = pack; IapBusy = true; pack.Message = null; s_AddonRefusal = null; IapChanged();
            if (s_Iap == null) s_Iap = IapMake();
            if (!pack.Known) yield return IapRefresh();   // (a retry: the store was not reachable, or the start had not asked yet)
            if (s_Iap == null || !pack.Known)
            {
                IapSay(pack, (IapError ?? "the Meta store did not answer") + ". Free films still work; try again later", true);
                IapBusy = false; IapChanged(); yield break;
            }
            if (!pack.Owned)
            {
                IapCheckingOut = true; IapChanged();
                Debug.Log("[Store] checkout requested: " + pack.Sku);
                var w = new IapWait(); try { s_Iap.Checkout(pack.Sku, (e, cancelled) => { if (w.Done) return; w.Err = e; w.B = cancelled; w.Done = true; }); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
                float end = Time.realtimeSinceStartup + 600f;   // (the viewer may take their time in the checkout)
                while (!w.Done && Time.realtimeSinceStartup < end) yield return null;
                IapCheckingOut = false;
                if (!w.Done) { w.Err = "the checkout did not answer"; }
                if (w.Err != null)
                {
                    IapSay(pack, w.B ? "purchase cancelled: nothing was charged" : "the purchase did not go through (" + IapAscii(w.Err) + ")", !w.B);
                    IapBusy = false; IapChanged(); yield break;
                }
                pack.Owned = true; pack.Known = true; pack.OwnedFrom = "checkout"; IapChanged();
                IapSay(pack, "bought - thank you. Getting the file ...", false);
            }
            // owned: is the file here?
            if (pack.Asset == null || !pack.Installed) yield return IapRefreshAssets();
            if (!pack.Installed && pack.Held != null) { yield return IapMount(pack); IapBusy = false; IapChanged(); yield break; }   // (the file was already on the headset)
            if (pack.Asset == null)
            {
                IapSay(pack, "the store offers no file for this add-on yet (or there is no network). Try again later", true);
                IapBusy = false; IapChanged(); yield break;
            }
            if (!pack.Installed)
            {
                yield return IapDownload(pack);
                if (!pack.Installed) { IapBusy = false; IapChanged(); yield break; }
            }
            yield return IapMount(pack);
            IapBusy = false; IapChanged();
        }

        int IapPercent() => IapTotal > 0 ? Mathf.Clamp(Mathf.FloorToInt(100f * IapGot / IapTotal), 0, 100) : 0;

        IEnumerator IapDownload(IapPack pack)
        {
            var a = pack.Asset;
            IapDownloading = true; IapGot = 0; IapTotal = 0; s_IapDlId = a.Id; s_IapDlDone = false; s_IapDlLast = Time.realtimeSinceStartup; IapChanged();
            Debug.Log($"[Store] download requested: asset {a.Id} ({AnatomyLibrary.Ascii(a.Path, 120)})");
            var w = new IapWait(); try { s_Iap.Download(a.Id, Into<string>(w)); } catch (Exception e) { w.Err = e.Message; w.Done = true; }
            float nextNote = 0f, nextPoll = Time.realtimeSinceStartup + 5f;
            while (!s_IapDlDone)
            {
                if (w.Done && w.Err != null)
                {
                    IapDownloading = false; IapSay(pack, "the download failed (" + IapAscii(w.Err) + "). Check the connection and press again", true); yield break;
                }
                if (w.A is string path && path.Length > 0) a.Path = path;
                if (Time.realtimeSinceStartup - s_IapDlLast > IapStall) { IapDownloading = false; IapSay(pack, $"the download stopped (no progress for {IapStall:0} s). Check the connection and press again", true); yield break; }
                if (Time.unscaledTime >= nextNote) { Notify($"ADD-ON {ModuleTitleForSku(pack.Sku)}: downloading {IapPercent()} % ...", false); nextNote = Time.unscaledTime + 1f; }
                if (Time.realtimeSinceStartup >= nextPoll)   // (no update notifications: the file's own status says when it is there)
                {
                    nextPoll = Time.realtimeSinceStartup + 5f;
                    var p = new IapWait(); try { s_Iap.Assets(Into<List<IapAsset>>(p)); } catch (Exception e) { p.Err = e.Message; p.Done = true; }
                    yield return IapAwait(p, "download status");
                    if (p.Err == null && IapPickAsset(p.A as List<IapAsset> ?? new List<IapAsset>(), pack.Sku) is IapAsset now && now.Id == a.Id && now.Status == "installed") { if (now.Path.Length > 0) a.Path = now.Path; s_IapDlDone = true; }
                }
                yield return null;
            }
            if (w.A is string finalPath && finalPath.Length > 0) a.Path = finalPath;
            a.Status = "installed"; IapGot = Math.Max(IapGot, IapTotal); IapDownloading = false; IapChanged();
            Debug.Log($"[Store] download complete: {AnatomyLibrary.Ascii(a.Path, 120)}");
        }

        // ---- the card's words in a store build --------------------------------------------------------------------------

        public string AddonActionLabel() => AddonActionLabel(MainPack);
        /// <summary>What every INSTALL ADD-ON button says now (dev: INSTALL ADD-ON).</summary>
        string AddonActionLabel(IapPack pack)
        {
            if (!AddonStoreMode) return AddonInstallLabel;
            int key = IapStamp * 131 + (IapDownloading ? IapPercent() : -1) + (ModuleStamp << 20) + (ModuleBusy ? 7 : 0);
            if (key == pack.LabelKey) return pack.Label;
            pack.LabelKey = key;
            string l;
            if (CellAddonMounted(pack.Sku) != null) l = "INSTALLED";
            else if (IapDownloading && s_IapActive == pack) l = $"DOWNLOADING {IapPercent()} %";
            else if (ModuleBusy) l = "INSTALLING ...";
            else if (IapCheckingOut && s_IapActive == pack) l = "CHECKOUT OPEN ...";
            else if (!pack.Known) l = IapError != null ? "TRY THE STORE AGAIN" : "CHECKING STORE ...";
            else if (!pack.Owned) l = "BUY ADD-ON" + (pack.Price.Length > 0 ? " " + pack.Price : "");
            else if (!pack.Installed && pack.Held == null) l = "DOWNLOAD ADD-ON";
            else l = AddonInstallLabel;
            return pack.Label = l;
        }

        /// <summary>The ADD-ONS card's state in a store build (null = the loader's own states apply: installed, unpacking ...).</summary>
        string IapCardState(out string col, IapPack pack = null)
        {
            pack = pack ?? MainPack;
            col = "#C9B07A";
            string say = string.IsNullOrEmpty(pack.Message) ? "" : "  -  " + pack.Message;
            if (IapDownloading && s_IapActive == pack) { col = "#FFFFFF"; return $"DOWNLOADING {IapPercent()} %" + (IapTotal > 0 ? $"  ({IapGot / 1048576} of {IapTotal / 1048576} MB)" : ""); }
            if (IapCheckingOut && s_IapActive == pack) { col = "#FFFFFF"; return "CHECKOUT OPEN IN THE META STORE ..."; }
            if (!pack.Known)
            {
                if (IapError != null) { col = "#FFC34D"; return "STORE NOT REACHABLE: " + IapError + say; }
                return "CHECKING THE META STORE ...";
            }
            if (!pack.Owned) return "BUY ADD-ON" + (pack.Price.Length > 0 ? "  " + pack.Price : "") + say;
            if (!pack.Installed && pack.Held == null) return "OWNED  -  NOT DOWNLOADED YET" + say;
            return "OWNED  -  READY TO INSTALL" + say;
        }

        public const string AddonStoreTip = "ADD-ON: buys the add-on in Meta's own checkout (the price is the store's), then downloads its file and opens it: "
                                          + "the greyed films unlock, no restart. Bought already (also on another headset)? It downloads it.";

#if ANATOMY_CUBE_PLATFORM
        /// <summary>The Meta Platform SDK (Oculus.Platform 205). Device only (IapMake): in the editor the platform does not answer.</summary>
        sealed class MetaIap : IIapBackend
        {
            public string Name => "Meta store";
            static string Err(Oculus.Platform.Message m) { try { return m == null ? "no answer" : m.GetError()?.Message ?? "error"; } catch (Exception e) { return e.Message; } }
            public void Init(Action<string> done)
            {
                if (Oculus.Platform.Core.IsInitialized()) { done(null); return; }
                var r = Oculus.Platform.Core.AsyncInitialize(StoreAppId);
                if (r == null) { done("the platform did not start"); return; }
                r.OnComplete(m =>
                {
                    if (m == null || m.IsError) done("platform: " + Err(m));
                    else if (m.Data != null && m.Data.Result != Oculus.Platform.Models.PlatformInitializeResult.Success) done("platform: " + m.Data.Result);
                    else done(null);
                });
            }
            public void Purchases(bool durableCache, Action<string, List<string>> done)
            {
                var r = durableCache ? Oculus.Platform.IAP.GetViewerPurchasesDurableCache() : Oculus.Platform.IAP.GetViewerPurchases();
                if (r == null) { done("the platform is not initialised", null); return; }
                var skus = new List<string>();
                void Page(Oculus.Platform.Message<Oculus.Platform.Models.PurchaseList> m)
                {
                    if (m == null || m.IsError || m.Data == null) { done(Err(m), null); return; }
                    foreach (var purchase in m.Data) if (purchase != null) skus.Add(purchase.Sku);
                    if (!m.Data.HasNextPage) { done(null, skus); return; }
                    var next = Oculus.Platform.IAP.GetNextPurchaseListPage(m.Data);
                    if (next == null) { done("the next purchase page is unavailable", null); return; }
                    next.OnComplete(Page);
                }
                r.OnComplete(Page);
            }
            public void Price(string sku, Action<string, string> done)
            {
                var r = Oculus.Platform.IAP.GetProductsBySKU(new[] { sku });
                if (r == null) { done("the platform is not initialised", null); return; }
                r.OnComplete(m =>
                {
                    if (m == null || m.IsError) { done(Err(m), null); return; }
                    string price = null; if (m.Data != null) foreach (var p in m.Data) if (p != null && p.Sku == sku) price = p.FormattedPrice;
                    done(price == null ? "the store does not list " + sku : null, price);
                });
            }
            public void Checkout(string sku, Action<string, bool> done)
            {
                var r = Oculus.Platform.IAP.LaunchCheckoutFlow(sku);
                if (r == null) { done("the platform is not initialised", false); return; }
                r.OnComplete(m =>
                {
                    if (m == null || m.IsError) { string e = Err(m); done(e, e.IndexOf("cancel", StringComparison.OrdinalIgnoreCase) >= 0); return; }
                    if (m.Data == null || m.Data.Sku != sku) { done("the store did not confirm the requested add-on", false); return; }
                    done(null, false);
                });
            }
            public void Assets(Action<string, List<IapAsset>> done)
            {
                var r = Oculus.Platform.AssetFile.GetList();
                if (r == null) { done("the platform is not initialised", null); return; }
                var files = new List<IapAsset>();
                void Page(Oculus.Platform.Message<Oculus.Platform.Models.AssetDetailsList> m)
                {
                    if (m == null || m.IsError || m.Data == null) { done(Err(m), null); return; }
                    foreach (var a in m.Data) if (a != null) files.Add(new IapAsset { Id = a.AssetId, Path = a.Filepath ?? "", Status = a.DownloadStatus ?? "", Iap = a.IapStatus ?? "", Meta = a.Metadata ?? "" });
                    if (!m.Data.HasNextPage) { done(null, files); return; }
                    var next = Oculus.Platform.AssetFile.GetNextAssetDetailsListPage(m.Data);
                    if (next == null) { done("the next asset page is unavailable", null); return; }
                    next.OnComplete(Page);
                }
                r.OnComplete(Page);
            }
            public void Download(ulong id, Action<string, string> done)
            {
                var r = Oculus.Platform.AssetFile.DownloadById(id);
                if (r == null) { done("the platform is not initialised", null); return; }
                r.OnComplete(m =>
                {
                    if (m == null || m.IsError) { done(Err(m), null); return; }
                    done(null, m.Data != null ? m.Data.Filepath : null);
                });
            }
            public void Listen(Action<ulong, long, long, bool> update)
            {
                Oculus.Platform.AssetFile.SetDownloadUpdateNotificationCallback(m =>
                {
                    if (m == null || m.IsError || m.Data == null) return;
                    var d = m.Data; update(d.AssetId != 0 ? d.AssetId : d.AssetFileId, d.BytesTransferred, (long)d.BytesTotal, d.Completed);
                });
            }
        }
#endif
    }
}
