using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NexusAndroid;

/// <summary>One element of a web page as the page's own layout gives it, in CSS pixels of the visible part.</summary>
internal sealed record WebNode(int Parent, string Kind, string Text, string Description, string Id, double X, double Y, double Width, double Height, string Flags);
/// <summary>The visible part of a page: what it holds and how it is laid on the screen.</summary>
internal sealed record WebView(string Url, double Ratio, double ViewX, double ViewY, double ViewWidth, double ViewHeight, List<WebNode> Nodes);

/// <summary>Web pages in the element tree. Since Chrome 158 (2026) a page is no longer in Android's accessibility tree
/// unless an accessibility service runs, which this tool never installs: the page came back as one empty "Web View",
/// where nothing could be read, aimed at by name, or judged before a tap. It is read instead through the browser's own
/// DevTools socket (what `web` uses), in a world apart that the page can neither see nor alter, and grafted into the
/// tree; when that is not possible (protected site, other browsers, closed socket), its words are read on the image by
/// Windows OCR like any drawn surface.</summary>
public sealed partial class NativeEngine
{
    /// <summary>Marks a page whose words must be read on the image: see Elements.</summary>
    internal const string Drawn = "drawn";
    internal const string OtherSiteFrame = "web.OtherSiteFrame";
    // Reads the visible page of a browser; replaced in tests.
    internal Func<string, string?, WebView?>? PageReader { get; set; }
    // The element of the page really under a point (its place in the list told), -1 for one that was not told; tests too.
    internal Func<double, double, int?>? PageHit { get; set; }
    // The page laid on the last screen read: where its CSS pixels stand. Null when no page is.
    private (int Left, double Start, WebView View)? laidPage;
    private PageLink? pageLink;
    private Timer? pageLinkTimer;
    private (string Package, string Phone, DateTime Until) pageUnavailable;
    private const int PageLinkIdleMs = 45_000;

    /// <summary>The empty web surfaces of a screen: a WebView without children, or the page area of a browser.</summary>
    internal static List<XElement> EmptyPages(XElement tree, int width, int height) => tree.Descendants("node").Where(n =>
    {
        if (n.HasElements)
            return false;
        var package = n.Attribute("package")?.Value ?? "";
        var kind = n.Attribute("class")?.Value ?? "";
        if (kind != "android.webkit.WebView" && !(BrowserSites.Known(package) && kind == "android.widget.FrameLayout" && (n.Attribute("content-desc")?.Value ?? "").Length > 0))
            return false;
        var (left, top, right, bottom) = ScreenParser.ParseBounds(n.Attribute("bounds")?.Value ?? "");
        return (long)(right - left) * (bottom - top) * 5 >= (long)width * height;
    }).ToList();

    /// <summary>The pages of a screen whose words are only on its image.</summary>
    private static List<(string Package, (int Left, int Top, int Right, int Bottom) Bounds)> DrawnPages(NativeScreen screen) => !screen.Xml.Contains(Drawn + "=", StringComparison.Ordinal) ? []
        : BrowserSites.Tree(screen.Xml)?.Descendants("node").Where(n => n.Attribute(Drawn) is not null).Select(n => (n.Attribute("package")?.Value ?? "", ScreenParser.ParseBounds(n.Attribute("bounds")?.Value ?? ""))).ToList() ?? [];
    /// <summary>The app whose drawn page is what shows at a point; null when none does. The browser's own bar is drawn over
    /// its page: the tree already names those.</summary>
    private static string? DrawnAt(NativeScreen screen, List<(string Package, (int Left, int Top, int Right, int Bottom) Bounds)> drawn, List<UiElement> elements, int x, int y) =>
        elements.Any(e => !e.IsOcr && (long)(e.Right - e.Left) * (e.Bottom - e.Top) * 8 < (long)screen.Width * screen.Height && x >= e.Left && x < e.Right && y >= e.Top && y < e.Bottom) ? null
        : drawn.Where(d => x >= d.Bounds.Left && x < d.Bounds.Right && y >= d.Bounds.Top && y < d.Bounds.Bottom).Select(d => d.Package).FirstOrDefault();
    /// <summary>The point falls on a page whose image could not be taken: a "Pay" button there would be pressed unjudged.</summary>
    private static bool Unseen(NativeScreen screen, List<UiElement> elements, int x, int y) => screen.Image is null && DrawnAt(screen, DrawnPages(screen), elements, x, y) is not null;

    /// <param name="ocr">Take the image a page needs when it can only be read on it.</param>
    private NativeScreen WithPages(NativeScreen screen, bool ocr)
    {
        laidPage = null;
        if (!screen.Xml.Contains("android.webkit.WebView", StringComparison.Ordinal) && !BrowserSites.Known(Foreground(screen)) || BrowserSites.Tree(screen.Xml) is not { } tree)
        {
            ClosePage();
            return screen;
        }
        var pages = EmptyPages(tree, screen.Width, screen.Height);
        if (pages.Count == 0)
            return screen;
        var drawn = false;
        foreach (var page in pages)
        {
            var package = page.Attribute("package")?.Value ?? "";
            // Nothing of a bank's page goes through DevTools: `web` never reads it, neither does a gesture.
            var address = BrowserSites.Address(tree, package);
            // The bar scrolled away, or none (an installed web app): the page's own address, asked before anything else of
            // it, says whether it is a bank's, for the guard and the recordings too.
            if (address is null && BrowserSites.Known(package) && PageAddress(package) is { } own)
                SetProtectedSite(package, stateDevice, BrowserSites.ProtectedAddress(own) == true);
            var view = BrowserSites.Known(package) && !OnProtectedSite(package, stateDevice) ? PageOf(package, address) : null;
            if (view is not null && BrowserSites.ProtectedAddress(view.Url) == true)
            {
                SetProtectedSite(package, stateDevice, true);
                view = null;
            }
            if (view is not null && pages.Count == 1 && Graft(page, view, screen, package) is { } start)
            {
                laidPage = (ScreenParser.ParseBounds(page.Attribute("bounds")!.Value).Left, start, view);
                continue;
            }
            page.SetAttributeValue(Drawn, "true");
            drawn = true;
        }
        var image = screen.Image;
        if (drawn && ocr && image is null)
            try
            {
                image = query.Screen(true).Image;
            }
            // A page with a video never stands still: its words stay unread this time, and nothing on it can be pressed by name,
            // nor by a point without the user's order (Unseen).
            catch (ScreenMovingException) { }
        return screen with { Xml = tree.ToString(), Image = image };
    }

    /// <summary>What the finger would really press at a point of the page on screen: asked of the page just before the
    /// gesture, since boxes alone do not tell which of two overlapping elements is in front. Null: no page is laid there.</summary>
    private UiElement? PressedInPage(int x, int y, List<UiElement> elements, UiElement? aimed, bool moving, bool confirmed)
    {
        if (laidPage is not { } page || aimed is { Window: > 0 } || aimed is not null && aimed.Web < 0 && !(aimed.ClassName is "android.widget.FrameLayout" or "android.webkit.WebView" && BrowserSites.Known(aimed.PackageName)) || PageReader is not null && PageHit is null)
            return null;
        var (cssX, cssY) = ((x - page.Left) / page.View.Ratio + page.View.ViewX, (y - page.Start) / page.View.Ratio + page.View.ViewY);
        if (cssY < page.View.ViewY || cssY >= page.View.ViewY + page.View.ViewHeight)
            return null;
        var hit = PageHit is { } asked ? asked(cssX, cssY) : pageLink?.Hit(cssX, cssY);
        if (hit == NothingToPress)
            return moving || confirmed ? null : throw new InvalidOperationException("Nothing that can be pressed, or that can be read, stands at this point of the page: nothing sent. To tap there anyway (the backdrop of a sheet, a map, a drawing), confirm=true only on the user's explicit order for this press");
        return hit is >= 0 and var index && elements.FirstOrDefault(e => e.Web == index) is { } element ? element
            : throw new InvalidOperationException(hit is null or -3 ? "The page changed or no longer answers: nothing pressed; look again" : "What stands at this point of the page is not in the list: nothing pressed; look again");
    }
    private const int NothingToPress = -2;
    /// <summary>The page's elements judged against what is really under the finger: a named one must be there, a point is
    /// the element found there.</summary>
    private UiElement? OnPage(JsonNode? target, int x, int y, UiElement? aimed, List<UiElement> elements, bool moving, bool confirmed)
    {
        if (PressedInPage(x, y, elements, aimed, moving, confirmed) is not { } real)
            return aimed;
        // A text whose centre holds a control of its own (a "Pay" button inside the sentence): that control is pressed.
        if (IsPoint(target) || aimed is null || (real.Clickable || real.Editable) && real.ZPath.StartsWith(aimed.ZPath + "/", StringComparison.Ordinal))
            return moving || real.Enabled ? real : throw new InvalidOperationException("Target disabled");
        return real.ZPath.StartsWith(aimed.ZPath, StringComparison.Ordinal) || aimed.ZPath.StartsWith(real.ZPath + "/", StringComparison.Ordinal) ? aimed : throw new InvalidOperationException("Target is covered by another element: nothing clicked");
    }

    /// <summary>Lays the page's elements over its surface and says where the page starts. Null when the geometry does not add up: better read nothing
    /// than press beside.</summary>
    internal static double? Graft(XElement surface, WebView view, NativeScreen screen, string package)
    {
        var (left, top, right, bottom) = ScreenParser.ParseBounds(surface.Attribute("bounds")?.Value ?? "");
        var typing = Keyboard(screen);
        var edge = typing is { } keys && keys.Top > top ? Math.Min(bottom, keys.Top) : bottom;
        // The page is drawn from under the browser's toolbar to the bottom of its surface; from the top of the surface when
        // that toolbar is scrolled away or stands at the bottom. With the keyboard open the page gives up some more height
        // to the suggestions above it, so only the toolbar tells where it starts.
        var height = view.ViewHeight * view.Ratio;
        double start = top;
        if (BrowserSites.Toolbar(surface.Document?.Root ?? surface, package, right - left) is { } bar)
        {
            if (bar.Top < (top + edge) / 2)
                start = bar.Bottom;
            else if (typing is null && Math.Abs(edge - height - top) > 8)
                edge = Math.Min(edge, bar.Top);
        }
        if (typing is null && Math.Abs(edge - height - start) > 8)
            start = Math.Abs(edge - height - top) <= 8 ? top : -1;
        else if (typing is null)
            start = edge - height;
        // Another window's page is as tall but not as wide.
        if (view.Ratio <= 0 || start < top - 8 || start + height > edge + 8 || Math.Abs(view.ViewWidth * view.Ratio - (right - left)) > 8)
            return null;
        string I(double value) => ((int)Math.Round(value)).ToString(CultureInfo.InvariantCulture);
        var root = new XElement("node", new XAttribute("text", ""), new XAttribute("resource-id", ""), new XAttribute("class", "android.webkit.WebView"), new XAttribute("package", package), new XAttribute("content-desc", ""), new XAttribute("enabled", "true"), new XAttribute("bounds", $"[{left},{I(Math.Max(top, start))}][{right},{edge}]"));
        var placed = new List<XElement>();
        foreach (var node in view.Nodes)
        {
            var x1 = Math.Clamp(left + (node.X - view.ViewX) * view.Ratio, left, right);
            var x2 = Math.Clamp(left + (node.X + node.Width - view.ViewX) * view.Ratio, left, right);
            var y1 = Math.Clamp(start + (node.Y - view.ViewY) * view.Ratio, Math.Max(top, start), edge);
            var y2 = Math.Clamp(start + (node.Y + node.Height - view.ViewY) * view.Ratio, Math.Max(top, start), edge);
            bool Has(char flag) => node.Flags.Contains(flag);
            var element = new XElement("node",
                new XAttribute("text", Clean(node.Text)), new XAttribute("resource-id", Clean(node.Id)), new XAttribute("class", node.Kind == "frame" ? OtherSiteFrame : "android.widget." + (node.Kind.Length > 0 ? node.Kind : "TextView")),
                new XAttribute("package", package), new XAttribute("content-desc", Clean(node.Description)), new XAttribute("bounds", $"[{I(x1)},{I(y1)}][{I(x2)},{I(y2)}]"), new XAttribute("drawing-order", placed.Count.ToString(CultureInfo.InvariantCulture)), new XAttribute("web", placed.Count.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("clickable", Has('c') ? "true" : "false"), new XAttribute("editable", Has('e') ? "true" : "false"), new XAttribute("focused", Has('f') ? "true" : "false"), new XAttribute("password", Has('p') ? "true" : "false"),
                new XAttribute("checkable", Has('k') ? "true" : "false"), new XAttribute("checked", Has('x') ? "true" : "false"), new XAttribute("selected", Has('s') ? "true" : "false"), new XAttribute("enabled", Has('d') ? "false" : "true"));
            (node.Parent >= 0 && node.Parent < placed.Count ? placed[node.Parent] : root).Add(element);
            placed.Add(element);
        }
        surface.Add(root);
        return start;
    }
    private static string Clean(string text) => string.Concat(text.Where(c => !char.IsSurrogate(c) && XmlConvertible(c) || char.IsSurrogate(c))).Trim();
    private static bool XmlConvertible(char c) => c is '\t' or '\n' or '\r' or >= ' ' and not ('\uFFFE' or '\uFFFF');

    private WebView? PageOf(string package, string? address)
    {
        if (PageReader is { } reader)
            return reader(package, address);
        if (pageUnavailable.Package == package && pageUnavailable.Phone == stateDevice && DateTime.UtcNow < pageUnavailable.Until)
            return null;
        try
        {
            if (pageLink is { } open && (open.Package != package || open.Phone != stateDevice || open.Serial != adb.SelectedSerial))
                ClosePage();
            var view = pageLink?.Read();
            // Same browser, other tab or other window: the page answering is no longer the one on screen.
            if (view is not null && HostOf(address) is { } shown && HostOf(view.Url) != shown)
                view = null;
            if (view is null)
            {
                ClosePage();
                pageLink = OpenPage(package, address);
                view = pageLink?.Read();
            }
            if (view is not null)
            {
                pageLinkTimer ??= new Timer(_ => ClosePageWhenIdle(), null, Timeout.Infinite, Timeout.Infinite);
                pageLinkTimer.Change(PageLinkIdleMs, Timeout.Infinite);
                return view;
            }
        }
        catch (Exception e) when (e is IOException or HttpRequestException or WebSocketException or JsonException or InvalidOperationException or TimeoutException || e is OperationCanceledException && !NativeSafety.Cancellation.Value.IsCancellationRequested)
        {
            NativeJournal.Engine("web page not read through DevTools (read on the image instead)", e);
        }
        ClosePage();
        // Not asked again at every read of a gesture: the image does meanwhile.
        pageUnavailable = (package, stateDevice, DateTime.UtcNow.AddSeconds(2));
        return null;
    }
    /// <summary>The address of the page on screen, nothing else of it; null when the browser does not say.</summary>
    private string? PageAddress(string package)
    {
        if (PageReader is { } reader)
            return reader(package, null)?.Url;
        if (pageUnavailable.Package == package && pageUnavailable.Phone == stateDevice && DateTime.UtcNow < pageUnavailable.Until)
            return null;
        try
        {
            if (pageLink is { } open && open.Package == package && open.Phone == stateDevice && open.Serial == adb.SelectedSerial && open.Address() is { } address)
                return address;
            ClosePage();
            pageLink = OpenPage(package, null);
            return pageLink?.Address();
        }
        catch (Exception e) when (e is IOException or HttpRequestException or WebSocketException or JsonException or InvalidOperationException or TimeoutException || e is OperationCanceledException && !NativeSafety.Cancellation.Value.IsCancellationRequested)
        {
            pageUnavailable = (package, stateDevice, DateTime.UtcNow.AddSeconds(2));
            return null;
        }
    }
    private void SetProtectedSite(string package, string phone, bool isProtected)
    {
        lock (protectedSites)
        {
            if (!isProtected)
                protectedSites.Remove((phone, package));
            else if (protectedSites.Add((phone, package)) && protectedSites.Count > ProtectedSitesKept)
                protectedSites.Remove(protectedSites.First(s => s != (phone, package)));
        }
    }
    private void ClosePageWhenIdle()
    {
        if (!Monitor.TryEnter(gate))
        {
            pageLinkTimer?.Change(PageLinkIdleMs, Timeout.Infinite);
            return;
        }
        try
        {
            ClosePage();
        }
        // Timer callback boundary: an adb server that hangs never stops the engine.
        catch (Exception e) when (NativeSafety.Recoverable(e)) { NativeJournal.Engine("browser link not closed cleanly", e); }
        finally { Monitor.Exit(gate); }
    }
    private void ClosePage()
    {
        if (pageLink is not { } link)
            return;
        pageLink = null;
        link.Dispose();
        if (link.Serial == adb.SelectedSerial)
            WebRemoveForward(link.Port);
    }
    /// <summary>The tab on screen: the visible page of this browser, whose host is the one its address bar shows.</summary>
    private PageLink? OpenPage(string package, string? address)
    {
        var name = DevToolsSockets(Shell("cat", "/proc/net/unix")).Select(s => s.Name).FirstOrDefault(n => SocketOwner(n) == package);
        if (name is null)
            return null;
        var port = WebForward(name);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(NativeSafety.Cancellation.Value);
            limit.CancelAfter(TimeSpan.FromSeconds(4));
            using var http = new HttpClient();
            var tabs = JsonNode.Parse(http.GetStringAsync("http://127.0.0.1:" + port + "/json/list", limit.Token).GetAwaiter().GetResult())?.AsArray().OfType<JsonObject>().Where(t => Str(t, "type") == "page" && Uri.TryCreate(Str(t, "webSocketDebuggerUrl"), UriKind.Absolute, out _)) ?? [];
            var host = HostOf(address);
            PageLink? onScreen = null;
            foreach (var tab in tabs.Where(t => host is null || HostOf(Str(t, "url")) == host).Take(8))
            {
                var link = PageLink.Open(package, stateDevice, adb.SelectedSerial ?? "", port, new Uri(Str(tab, "webSocketDebuggerUrl")).PathAndQuery, limit.Token);
                if (link?.Address() is null)
                {
                    link?.Dispose();
                    continue;
                }
                if (onScreen is not null)
                {
                    // Two windows of the browser side by side: nothing says which is the active one, the image does.
                    link.Dispose();
                    onScreen.Dispose();
                    return null;
                }
                onScreen = link;
            }
            if (onScreen is not null)
                port = 0;
            return onScreen;
        }
        finally
        {
            if (port != 0)
                WebRemoveForward(port);
        }
    }
    internal static string SocketOwner(string socket) => socket switch
    {
        "chrome_devtools_remote" => "com.android.chrome",
        "Terrace_devtools_remote" => "com.sec.android.app.sbrowser",
        _ => socket.Replace("_devtools_remote", "", StringComparison.Ordinal),
    };
    private static string? HostOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || address.Any(char.IsWhiteSpace))
            return null;
        var bare = Regex.Replace(address, @"^https?://", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).Split('/', '?', '#')[0];
        bare = Regex.Replace(bare, @"^(?:www|m)\.", "", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant).ToLowerInvariant();
        // The bar shows "café.fr", the page answers "xn--caf-dma.fr".
        try
        {
            return new IdnMapping().GetAscii(bare);
        }
        catch (ArgumentException) { return bare; }
    }

    /// <summary>One DevTools connection to the tab on screen, kept while the agent works on it.</summary>
    private sealed class PageLink : IDisposable
    {
        public required string Package { get; init; }
        public required string Phone { get; init; }
        public required string Serial { get; init; }
        public required int Port { get; init; }
        private readonly ClientWebSocket socket = new();
        private int sent, world;
        public static PageLink? Open(string package, string phone, string serial, int port, string path, CancellationToken limit)
        {
            var link = new PageLink { Package = package, Phone = phone, Serial = serial, Port = port };
            try
            {
                link.socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port + path), limit).GetAwaiter().GetResult();
                return link;
            }
            catch (Exception e) when (e is WebSocketException or HttpRequestException)
            {
                link.Dispose();
                return null;
            }
        }
        /// <summary>The address of this tab when it is the one on screen; nothing else is read.</summary>
        public string? Address() => Ask("document.visibilityState === 'visible' ? location.href : ''") is { Length: > 0 } address ? address : null;
        /// <summary>See PageHit; null when the page navigated since it was read.</summary>
        public int? Hit(double x, double y) => world != 0 && int.TryParse(Ask(string.Create(CultureInfo.InvariantCulture, $"globalThis.nexusHit ? String(nexusHit({x}, {y})) : ''"), again: false), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var index) ? index : null;
        /// <summary>The visible page, or null when this tab is not the one on screen or no longer answers.</summary>
        public WebView? Read() => Address() is { } address && BrowserSites.ProtectedAddress(address) != true && Ask(PageScript) is { Length: > 0 } json ? Parse(json) : null;
        private string? Ask(string script, bool again = true)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(NativeSafety.Cancellation.Value);
            limit.CancelAfter(1500);
            try
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    if (world == 0)
                    {
                        var frame = Call("Page.getFrameTree", [], limit.Token)?["frameTree"]?["frame"]?["id"]?.ToString();
                        if (frame is null)
                            return null;
                        // A world of its own: same page, own JavaScript. The page neither sees it nor changes what it reads.
                        world = Call("Page.createIsolatedWorld", new JsonObject { ["frameId"] = frame }, limit.Token)?["executionContextId"]?.GetValue<int>() ?? 0;
                        if (world == 0)
                            return null;
                    }
                    var answer = Call("Runtime.evaluate", new JsonObject { ["expression"] = script, ["contextId"] = world, ["returnByValue"] = true }, limit.Token);
                    if (answer?["exceptionDetails"] is not null)
                        return null;
                    if (answer?["result"]?["value"] is { } value)
                        return value.ToString();
                    if (!again)
                        return null;
                    world = 0;  // the page navigated: its worlds are gone
                }
                return null;
            }
            catch (Exception e) when (e is WebSocketException or IOException || e is OperationCanceledException && !NativeSafety.Cancellation.Value.IsCancellationRequested) { return null; }
        }
        private JsonObject? Call(string method, JsonObject parameters, CancellationToken limit)
        {
            var id = ++sent;
            socket.SendAsync(Encoding.UTF8.GetBytes(new JsonObject { ["id"] = id, ["method"] = method, ["params"] = parameters }.ToJsonString()), WebSocketMessageType.Text, true, limit).GetAwaiter().GetResult();
            var chunk = new byte[65536];
            while (true)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult part;
                do
                {
                    part = socket.ReceiveAsync(chunk, limit).GetAwaiter().GetResult();
                    if (part.MessageType == WebSocketMessageType.Close || message.Length > 8 * 1024 * 1024)
                        throw new IOException("Page closed its DevTools connection");
                    message.Write(chunk, 0, part.Count);
                } while (!part.EndOfMessage);
                if (JsonNode.Parse(message.ToArray()) is JsonObject answer && answer["id"]?.GetValue<int>() == id)
                    return answer["result"] as JsonObject;
            }
        }
        public void Dispose() => socket.Dispose();
    }
    internal static WebView? Parse(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject page || page["v"]?.GetValue<bool>() != true)
            return null;
        double N(JsonNode? value) => value?.GetValue<double>() ?? 0;
        var nodes = page["n"]!.AsArray().OfType<JsonArray>().Select(r => new WebNode((int)N(r[0]), r[1]!.ToString(), r[2]!.ToString(), r[3]!.ToString(), r[4]!.ToString(), N(r[5]), N(r[6]), N(r[7]), N(r[8]), r[9]!.ToString())).ToList();
        return new(Str(page, "u"), N(page["r"]), N(page["x"]), N(page["y"]), N(page["w"]), N(page["h"]), nodes);
    }
    // Read only: no event, no change to the page; the list of what was told stays in this world, for PageHit. Every
    // member comes from its prototype: a form whose field is named "type" or "children" hides its own. Passwords and card
    // or one-time codes are never read, only that the field exists. What is clipped away, transparent or behind another
    // element (a cookie banner) is left out, as it is for a person.
    private const string PageScript = """
        (() => {
          const get = (p, k) => { const g = Object.getOwnPropertyDescriptor(p, k).get; return e => g.call(e); };
          const E = Element.prototype, N = Node.prototype, one = s => (s || '').replace(/[\uE000-\uF8FF\u{F0000}-\u{10FFFF}]/gu, '').replace(/\s+/g, ' ').trim();
          const kidsE = get(E, 'children'), kids = r => r instanceof Element ? kidsE(r) : r.children, nodes = get(N, 'childNodes'), inner = get(HTMLElement.prototype, 'innerText'), whole = get(N, 'textContent'), docOf = get(N, 'ownerDocument'), up = get(N, 'parentNode'), shadow = get(E, 'shadowRoot'), tagOf = get(E, 'tagName'), idOf = get(E, 'id');
          const attr = (e, k) => E.getAttribute.call(e, k) || '', has = (e, k) => E.hasAttribute.call(e, k), box = e => E.getBoundingClientRect.call(e), holds = (a, b) => N.contains.call(a, b), find = (e, q) => E.querySelector.call(e, q), all = (e, q) => E.querySelectorAll.call(e, q);
          const text = e => e instanceof HTMLElement ? inner(e) : whole(e);
          // Half an emoji, left by a cut, would make the whole page unreadable.
          const part = (s, n) => String(s || '').slice(0, n).replace(/\p{Surrogate}/gu, '');
          const ROLES = { button: 'Button', link: 'Link', checkbox: 'CheckBox', radio: 'RadioButton', switch: 'Switch', tab: 'Button', menuitem: 'Button', option: 'Button', combobox: 'Spinner', slider: 'SeekBar', textbox: 'EditText', searchbox: 'EditText' };
          const lower = e => tagOf(e).toLowerCase(), control = t => /^(input|button|select|textarea)$/.test(t);
          const kindOf = e => control(lower(e)) ? (e.type || '').toLowerCase() : '';
          const editable = e => { const t = lower(e), p = up(e); return t === 'textarea' || t === 'input' && !/^(button|submit|reset|image|checkbox|radio|range|file|color|hidden)$/.test(kindOf(e)) || e.isContentEditable === true && !(p && p.isContentEditable === true); };
          // An icon the keyboard reaches, with a name and no text: a button that does not say so.
          const named = e => has(e, 'tabindex') && attr(e, 'tabindex') >= 0 && !attr(e, 'role') && !!(attr(e, 'aria-label') || attr(e, 'title')) && !one(text(e));
          const pointer = e => getComputedStyle(e).cursor === 'pointer';
          const pressable = e => { const t = lower(e), p = up(e); return editable(e) || (t === 'a' || t === 'area') && has(e, 'href') || /^(button|input|select|summary|video|audio)$/.test(t) || attr(e, 'role').toLowerCase() in ROLES || has(e, 'onclick') || named(e) || pointer(e) && !(p instanceof Element && pointer(p)); };
          const secret = e => { const t = kindOf(e); if (t === 'password') return true; if (!t) return false; const a = ' ' + attr(e, 'autocomplete').toLowerCase() + ' '; return / (cc-csc|cc-number|one-time-code|current-password|new-password) /.test(a) || /(^|[^a-z])(cvv2?|cvc2?|csc|cryptogramme|security.?code|otp|password|passwd|pwd|passcode|mot.?de.?passe|mdp|pin|secret)([^a-z]|$)/i.test([attr(e, 'name'), idOf(e), attr(e, 'aria-label'), attr(e, 'placeholder')].join(' ')); };
          const drawn = (e, side) => { const c = getComputedStyle(e, side).content || ''; const m = c.match(/^"(.*)"$/); return m ? one(m[1]) : ''; };
          const name = (e, doc) => {
            const by = one(attr(e, 'aria-labelledby')); let t = by ? one(by.split(' ').map(i => { const x = doc.getElementById(i); return x ? whole(x) : ''; }).join(' ')) : '';
            t = t || one(attr(e, 'aria-label')); if (!t && control(lower(e)) && e.labels && e.labels.length) t = one(text(e.labels[0]));
            return t || one(attr(e, 'alt')) || one(attr(e, 'placeholder')) || one(attr(e, 'title'));
          };
          // An icon button is named by what it holds, or by what its style draws.
          const within = e => { for (const c of all(e, '[aria-label],[title],[alt],title')) { const t = one(attr(c, 'aria-label')) || one(attr(c, 'title')) || one(attr(c, 'alt')) || (lower(c) === 'title' ? one(whole(c)) : ''); if (t) return t; } return drawn(e, '::before') || drawn(e, '::after'); };
          // What is told of an element: its text and its name.
          const say = (e, doc) => {
            const tag = lower(e), type = kindOf(e), edit = editable(e), check = type === 'checkbox' || type === 'radio' || /^(checkbox|radio|switch)$/.test(attr(e, 'role').toLowerCase());
            let t = secret(e) ? '' : tag === 'input' || tag === 'textarea' ? (check || type === 'image' || type === 'file' ? '' : e.value) : tag === 'select' ? (e.selectedOptions[0] ? e.selectedOptions[0].text : '') : text(e);
            if (!edit) t = one(t);
            let label = tag === 'iframe' ? 'frame of another site' : name(e, doc);
            if (pressable(e) && !edit && !t && !label) label = within(e) || (tag === 'input' && /^(submit|reset|image)$/.test(type) ? type : '');
            return [t, label, check];
          };
          const deep = (root, x, y) => { let t = root.elementFromPoint(x, y); while (t && shadow(t)) { const u = shadow(t).elementFromPoint(x, y); if (!u || u === t) break; t = u; } return t; };
          // A frame drawn turned, skewed or mirrored is told as one that cannot be read; a scaled one is measured.
          const turned = e => { for (let n = e; n instanceof Element; n = up(n)) { const c = getComputedStyle(n), m = c.transform; if (c.rotate && c.rotate !== 'none' || /-/.test(c.scale || '')) return true; if (m && m !== 'none') { const d = new DOMMatrixReadOnly(m); if (!d.is2D || d.a <= 0 || d.d <= 0 || Math.abs(d.b) > 1e-6 || Math.abs(d.c) > 1e-6) return true; } } return false; };
          const inside = f => { try { return f.contentDocument && !turned(f) ? f.contentDocument : null; } catch { return null; } };
          const scale = (f, r) => [f.offsetWidth ? r.width / f.offsetWidth : 1, f.offsetHeight ? r.height / f.offsetHeight : 1];
          // The chain of elements really under a point of the whole page, frames crossed, innermost first.
          const under = (x, y) => {
            let doc = document; const chain = [];
            while (true) {
              const t = deep(doc, x, y); if (!t) return chain;
              const own = []; for (let n = t; n; n = up(n) || n.host) if (n instanceof Element || n.nodeType === 1) own.push(n);
              chain.unshift(...own);
              const next = lower(t) === 'iframe' ? inside(t) : null; if (!next) return chain;
              const r = box(t), [kx, ky] = scale(t, r); x = (x - r.left) / kx - t.clientLeft; y = (y - r.top) / ky - t.clientTop; doc = next;
            }
          };
          const vv = visualViewport, view = [vv.offsetLeft, vv.offsetTop, vv.offsetLeft + vv.width, vv.offsetTop + vv.height], out = [], told = [];
          const cut = (a, b) => [Math.max(a[0], b[0]), Math.max(a[1], b[1]), Math.min(a[2], b[2]), Math.min(a[3], b[3])];
          // (dx, dy, kx, ky): the frame's place and scale; clip: what cuts the element, placed: what cuts one laid out from
          // its positioned ancestor, frame: what cuts one fixed to the view.
          const walk = (root, doc, parent, [dx, dy, kx, ky], clip, placed, frame) => {
            for (const e of kids(root)) {
              if (out.length >= 600) return;
              try {
                const tag = lower(e); if (/^(script|style|template|noscript|head)$/.test(tag)) continue;
                const css = getComputedStyle(e); if (css.display === 'none') continue;
                const lay = r => [r.left * kx + dx, r.top * ky + dy, r.right * kx + dx, r.bottom * ky + dy], fits = b => b[2] - b[0] >= 1 && b[3] - b[1] >= 1;
                const full = lay(box(e)), base = css.position === 'fixed' ? frame : css.position === 'absolute' ? placed : clip;
                let b = cut(full, base);
                // A link cut at the end of a line: its first visible piece, not the box around both.
                if (css.display === 'inline') { const pieces = [...E.getClientRects.call(e)].map(r => cut(lay(r), base)).filter(fits); if (pieces.length > 1) b = pieces.find(p => under((p[0] + p[2]) / 2, (p[1] + p[3]) / 2).includes(e)) || pieces[0]; }
                // The real checkbox of a styled switch is transparent over its drawing, and takes the press.
                const clear = /^(checkbox|radio|file)$/.test(kindOf(e)) && fits(b) && under((b[0] + b[2]) / 2, (b[1] + b[3]) / 2)[0] === e;
                const seen = fits(b) && (clear || E.checkVisibility ? clear || E.checkVisibility.call(e, { opacityProperty: true, visibilityProperty: true, contentVisibilityAuto: false }) : css.visibility !== 'hidden' && css.opacity !== '0') || css.display === 'contents';
                let mine = parent, stop = false;
                if (seen && css.display !== 'contents') {
                  const press = pressable(e), edit = editable(e), type = kindOf(e), role = attr(e, 'role').toLowerCase(), other = tag === 'iframe', words = [...nodes(e)].some(n => n.nodeType === 3 && n.data.trim());
                  if (press || words || other || tag === 'img' && one(attr(e, 'alt'))) {
                    const chain = under((b[0] + b[2]) / 2, (b[1] + b[3]) / 2);
                    if (chain.length && (chain.includes(e) || !press && holds(chain[0], e))) {
                      const page = other ? inside(e) : null;
                      if (page && page.documentElement) {
                        const r = box(e), [sx, sy] = scale(e, r), fx = kx * sx, fy = ky * sy, left = full[0] + e.clientLeft * fx, top = full[1] + e.clientTop * fy, area = cut([left, top, left + e.clientWidth * fx, top + e.clientHeight * fy], b);
                        walk(page, page, parent, [left, top, fx, fy], area, area, area); stop = true;
                      } else {
                        const hide = secret(e), [t, label, check] = say(e, doc);
                        const active = press && (doc.activeElement === e || root.activeElement === e);
                        const flags = (press ? 'c' : '') + (edit ? 'e' : '') + (active ? 'f' : '') + (hide ? 'p' : '') + (check ? 'k' : '') + (check && e.checked === true || attr(e, 'aria-checked') === 'true' ? 'x' : '') + (attr(e, 'aria-selected') === 'true' || (attr(e, 'aria-current') || 'false') !== 'false' ? 's' : '') + (control(tag) && e.disabled === true || attr(e, 'aria-disabled') === 'true' ? 'd' : '');
                        const kind = other ? 'frame' : edit ? 'EditText' : type === 'checkbox' ? 'CheckBox' : type === 'radio' ? 'RadioButton' : type === 'range' ? 'SeekBar' : tag === 'select' ? 'Spinner' : ROLES[role] || (tag === 'a' && press ? 'Link' : press ? 'Button' : tag === 'img' ? 'ImageView' : 'TextView');
                        // Bold or linked words inside a paragraph already told: only what can be pressed is told again.
                        if (!(kind === 'TextView' && !label && parent >= 0 && out[parent][2].includes(part(t, 300)))) {
                          out.push([parent, kind, part(t, edit ? 4000 : 300), part(label, 200), part(idOf(e), 80), b[0], b[1], b[2] - b[0], b[3] - b[1], flags]);
                          told.push(e); mine = out.length - 1;
                        }
                        stop = edit || tag === 'select' || !press && words && !find(e, 'a,button,input,select,textarea,summary,iframe,img,[role],[onclick]');
                      }
                    }
                  }
                }
                if (stop) continue;
                const area = /^(visible|)$/.test(css.overflowX) && /^(visible|)$/.test(css.overflowY) || css.display === 'contents' || tag === 'body' || tag === 'html' ? base : cut(base, full);
                const held = css.position !== 'static' || css.transform !== 'none' ? area : placed;
                if (shadow(e)) walk(shadow(e), doc, mine, [dx, dy, kx, ky], area, held, frame);
                walk(e, doc, mine, [dx, dy, kx, ky], area, held, frame);
              } catch { /* one element that cannot be read does not lose the page: a press on it is refused, see hit */ }
            }
          };
          const visible = document.visibilityState === 'visible';
          if (visible && document.documentElement) walk(document, document, -1, [0, 0, 1, 1], view, view, view);
          // What a finger would press at a point: the innermost button, link or field there, else the text told; -1 when it is
          // one that was not told; -2 when nothing there can be pressed, or nothing that can be seen into (a drawing, a closed
          // component); -3 when the button's words have changed since.
          const veiled = e => { const t = lower(e); return /^(canvas|object|embed|frame)$/.test(t) || t.includes('-') && !shadow(e) && E.matches.call(e, ':defined')
            || /^(article|aside|blockquote|div|footer|h[1-6]|header|main|nav|p|section|span)$/.test(t) && !shadow(e) && !kids(e).length && !one(whole(e)); };
          const judged = e => {
            const i = told.indexOf(e); if (i < 0 || editable(e) || lower(e) === 'select') return i;
            const [t, label] = say(e, docOf(e)); return part(t, 300) !== out[i][2] || part(label, 200) !== out[i][3] ? -3 : i;
          };
          globalThis.nexusHit = (x, y) => {
            const chain = under(x, y); let first = -2, hidden = false;
            for (let k = 0; k < chain.length; k++) {
              const e = chain[k];
              try {
                if (lower(e) === 'iframe') return k ? first : told.indexOf(e);
                if (lower(e) === 'label' && e.control && /^(button|submit|reset|image)$/.test(kindOf(e.control))) return judged(e.control);
                if (pressable(e)) return judged(e);
                if (k === 0) hidden = veiled(e);
                if (first === -2 && !hidden) { const i = told.indexOf(e); if (i >= 0) first = i; }
              } catch { return -1; }
            }
            return first;
          };
          return JSON.stringify({ v: visible, u: location.href, r: devicePixelRatio * vv.scale, x: vv.offsetLeft, y: vv.offsetTop, w: vv.width, h: vv.height, n: out });
        })()
        """;
}
