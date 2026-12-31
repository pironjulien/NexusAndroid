using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using NexusAndroid.Tests.Engine;

namespace NexusAndroid.Tests.Utilities;

/// <summary>Engine utilities on injected transports, never adb or a real phone (former test_native_utilities.py):
/// messages, drafts, notifications, apps, logs and intents, each call through FixtureDriver. Test images are built with
/// the engine's own PNG/JPEG encoders (ImageChain); EXIF orientation JPEGs get a hand-made APP1 Exif segment.</summary>
public sealed class NativeUtilitiesTests
{
    private const string ThreadUri = "content://mms-sms/conversations?simple=true";
    private const string CanonicalUri = "content://mms-sms/canonical-addresses";

    // ------------------------------------------------------------------ helpers

    private static JsonObject Call(string tool, JsonObject args, JsonObject fixture) => FixtureDriver.Call(tool, args, fixture);

    private static JsonObject Result(JsonObject result) => result["response"]!["result"]!.AsObject();

    private static IEnumerable<JsonObject> Blocks(JsonObject result) => Result(result)["content"]?.AsArray().OfType<JsonObject>() ?? [];

    private static string Text(JsonObject result) => string.Join("\n", Blocks(result).Select(block => block["text"]?.ToString() ?? ""));

    private static bool IsError(JsonObject result) => Result(result)["isError"]?.GetValue<bool>() == true;

    private static string Success(JsonObject result)
    {
        Assert.False(IsError(result), result.ToJsonString());
        return Text(result);
    }

    private static List<string> Commands(JsonObject result) => result["commands"]!.AsArray().Select(c => c!.ToString()).ToList();

    private static List<JsonObject> QueryCalls(JsonObject result) => result["query_calls"]!.AsArray().OfType<JsonObject>().ToList();

    private static JsonObject Json(string text) => JsonNode.Parse(text)!.AsObject();

    private static JsonObject Queries(JsonObject fixture) => fixture["queries"]!.AsObject();

    /// <summary>a before b, both present (Python body.index(a) &lt; body.index(b)).</summary>
    private static void Before(string body, string first, string second)
    {
        Assert.Contains(first, body);
        Assert.Contains(second, body);
        Assert.True(body.IndexOf(first, StringComparison.Ordinal) < body.IndexOf(second, StringComparison.Ordinal), $"'{first}' should come before '{second}'");
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var index = text.IndexOf(part, StringComparison.Ordinal); index >= 0; index = text.IndexOf(part, index + part.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static JsonObject Conversations() => Json($$$"""
        {"shell": {"getprop gsm.sim.operator.iso-country": "fr\n"}, "queries": {
          "{{{CanonicalUri}}}": [{"_id": "1", "address": "+33612345678"}, {"_id": "2", "address": "+33699999999"}],
          "{{{ThreadUri}}}": [
            {"_id": "7", "date": "2001", "snippet": "new", "recipient_ids": "1", "message_count": "3", "read": "0"},
            {"_id": "8", "date": "1001", "snippet": "old", "recipient_ids": "2", "message_count": "1", "read": "1", "archived": "1"},
            {"_id": "9", "date": "3001", "snippet": "empty draft", "recipient_ids": "1", "message_count": "0"}
          ]}}
        """);

    // ------------------------------------------------------------------ messages

    [Fact]
    public void ConversationPageBeforeFiltersBeforeLimitAndKeepsCursor()
    {
        var result = Call("messages", Json("""{"limit": 1, "before": "2001"}"""), Conversations());
        var body = Success(result);
        Assert.Contains("[8]", body);
        Assert.DoesNotContain("[7]", body);
        Assert.DoesNotContain("[9]", body);
        Assert.Contains("hidden in the app", body);
        // With its offset: without it, the hour that comes twice in autumn was read back an hour too late.
        Assert.Matches(@"messages\(before=""[\d-]+T[\d:.]+[+-]\d\d:\d\d#8""\)", body);
        var query = QueryCalls(result).First(row => row["uri"]!.ToString() == ThreadUri);
        Assert.Equal("message_count>0 AND date<2001", query["where"]!.ToString());
    }

    [Fact]
    public void ContactUsesLatestOneToOneThreadAndNormalizesSimNumbers()
    {
        var fixture = Conversations();
        Queries(fixture)["content://com.android.contacts/data/phones/filter/Alice"] = JsonNode.Parse("""
            [{"display_name": "Alice", "data1": "06 12 34 56 78"}, {"display_name": "Alice", "data1": "+33 6 12 34 56 78"}]
            """);
        Queries(fixture)[ThreadUri]!.AsArray().Add(Json("""{"_id": "10", "date": "4001", "recipient_ids": "1 2", "message_count": "4"}"""));
        Queries(fixture)["content://sms"] = JsonNode.Parse("""[{"_id": "1", "thread_id": "7", "date": "2000", "type": "1", "read": "0", "body": "hello Alice"}]""");
        var body = Success(Call("messages", Json("""{"contact": "Alice", "images": 0}"""), fixture));
        Assert.Contains("Conversation [7]", body);
        Assert.Contains("hello Alice", body);
        Assert.DoesNotContain("Conversation [10]", body);
    }

    [Fact]
    public void ContactAmbiguityIsRefused()
    {
        var fixture = Conversations();
        Queries(fixture)["content://com.android.contacts/data/phones/filter/Al"] = JsonNode.Parse("""
            [{"display_name": "Alice", "data1": "0612345678"}, {"display_name": "Albert", "data1": "0699999999"}]
            """);
        var result = Call("messages", Json("""{"contact": "Al"}"""), fixture);
        Assert.True(IsError(result));
        Assert.Contains("Several contacts", Text(result));
    }

    [Fact]
    public void AContactWhoseNameBeginsAnotherIsFoundByHisOwn()
    {
        var fixture = Conversations();
        Queries(fixture)["content://com.android.contacts/data/phones/filter/paul"] = JsonNode.Parse("""
            [{"display_name": "Paul Martin", "data1": "0699999999"}, {"display_name": "Paul", "data1": "0612345678"}]
            """);
        Assert.Contains("Conversation [7]", Success(Call("messages", Json("""{"contact": "paul", "images": 0}"""), fixture)));
    }

    [Fact]
    public void AListOfContactsOrEventsCutShortSaysSo()
    {
        string Info(string args, string uri, int count)
        {
            var rows = new JsonArray();
            for (var i = 0; i < count; i++)
            {
                rows.Add((JsonNode?)new JsonObject
                {
                    ["display_name"] = "Alice " + i,
                    ["data1"] = "+3361234" + (5000 + i).ToString(CultureInfo.InvariantCulture),
                    ["title"] = "Event " + i,
                    ["allDay"] = "1",
                    ["begin"] = (1793232000000 + i * 86400000L).ToString(CultureInfo.InvariantCulture),
                });
            }
            return Success(Call("info", Json(args), new JsonObject { ["queries"] = new JsonObject { [uri] = rows } }));
        }
        const string Contacts = """{"kind": "contacts", "query": "Alice"}""", Calendar = """{"kind": "calendar", "days": 60}""";
        const string People = "content://com.android.contacts/data/phones/filter/*", Events = "content://com.android.calendar/instances/when/*";
        Assert.Contains("… 2 more not shown: narrow with query", Info(Contacts, People, 32));
        Assert.DoesNotContain("not shown", Info(Contacts, People, 30));
        // Its last days seemed free.
        Assert.Contains($"… 3 more from {DateTimeOffset.FromUnixTimeMilliseconds(1793232000000 + 60 * 86400000L).UtcDateTime.ToString("ddd dd/MM", CultureInfo.InvariantCulture)} not shown: ask for fewer days", Info(Calendar, Events, 63));
        Assert.DoesNotContain("not shown", Info(Calendar, Events, 60));
    }

    [Theory]
    [InlineData("not a date")]
    [InlineData("2026-99-90")]
    [InlineData("10/12/2026")]
    public void MessageInvalidCursorReadsNoMessageTables(string value)
    {
        var result = Call("messages", new JsonObject { ["before"] = value }, new JsonObject());
        Assert.True(IsError(result));
        Assert.Contains("ISO date", Text(result));
        Assert.Empty(QueryCalls(result));
    }

    [Fact]
    public void ThreadMergeBoundaryAttachmentMentionsAndChronologicalOrder()
    {
        var fixture = Conversations();
        Queries(fixture)["content://sms"] = JsonNode.Parse("""
            [{"_id": "1", "thread_id": "7", "date": "1001", "body": "old sms", "type": "2", "read": "1"},
             {"_id": "2", "thread_id": "7", "date": "3001", "body": "new sms", "type": "1", "read": "0"},
             {"_id": "3", "thread_id": "7", "date": "5000", "body": "outside boundary", "type": "1"}]
            """);
        Queries(fixture)["content://mms"] = JsonNode.Parse("""[{"_id": "4", "thread_id": "7", "date": "2", "msg_box": "1", "read": "0"}]""");
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""
            [{"_id": "30", "mid": "4", "ct": "text/plain", "text": "middle mms"},
             {"_id": "31", "mid": "4", "ct": "image/png"}, {"_id": "32", "mid": "4", "ct": "video/mp4"}]
            """);
        var result = Call("messages", Json("""{"conversation": 7, "limit": 3, "before": "4001", "images": 0}"""), fixture);
        var body = Success(result);
        Before(body, "old sms", "middle mms");
        Before(body, "middle mms", "new sms");
        Assert.DoesNotContain("outside boundary", body);
        Assert.Contains("image not shown", body);
        Assert.Contains("video not shown", body);
        Assert.Contains("older: messages(conversation=7", body);
        Assert.Equal("thread_id=7 AND date<5", QueryCalls(result).First(r => r["uri"]!.ToString() == "content://mms")["where"]!.ToString());
        Assert.All(Blocks(result), block => Assert.NotEqual("image", block["type"]?.ToString()));
    }

    [Fact]
    public void RcsBusinessCardShowsTitleTextAndButtons()
    {
        var fixture = Conversations();
        Queries(fixture)["content://mms"] = JsonNode.Parse("""[{"_id": "4", "thread_id": "7", "date": "2", "msg_box": "1", "read": "1"}]""");
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""[{"_id": "40", "mid": "4", "ct": "application/vnd.gsma.botmessage.v1.0+json"}]""");
        var card = """{"message":{"generalPurposeCard":{"content":{"title":"Promo","description":"Cauliflower at 1,59€","media":{"mediaUrl":"https://x/img"},"suggestions":[{"action":{"displayText":"See offers","postback":{"data":"CTA_1"},"urlAction":{"openUrl":{"url":"https://shop.example/promo"}}}},{"reply":{"displayText":"STOP","postback":{"data":"stop"}}}]}}}}""";
        fixture["exec_out"] = new JsonObject { ["content read --uri content://mms/part/"] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(card)) };
        var body = Success(Call("messages", Json("""{"conversation": 7, "images": 0}"""), fixture));
        Assert.Contains("[RCS business card] Promo — Cauliflower at 1,59€", body);
        Assert.Contains("See offers → https://shop.example/promo", body);
        Assert.Contains("| STOP]", body);
        Assert.DoesNotContain("not shown", body);
        Assert.DoesNotContain("CTA_1", body);
    }

    [Fact]
    public void ThreadOutputKeepsMessageBoundariesAndMasksBeforeBudget()
    {
        var fixture = Conversations();
        var longText = string.Concat(Enumerable.Repeat("long text ", 3000));
        Queries(fixture)["content://sms"] = new JsonArray(Enumerable.Range(0, 4).Select(index => (JsonNode?)new JsonObject
        {
            ["_id"] = index.ToString(CultureInfo.InvariantCulture),
            ["thread_id"] = "7",
            ["date"] = (10000 + index).ToString(CultureInfo.InvariantCulture),
            ["type"] = "1",
            ["body"] = $"message{index}: " + longText,
        }).ToArray());
        var body = Success(Call("messages", Json("""{"conversation": 7, "limit": 4, "images": 0}"""), fixture));
        Assert.True(body.Length <= 60000, "body length " + body.Length);
        Assert.Contains("message3:", body);
        Assert.Contains("older:", body);
        Assert.DoesNotContain("message0:", body);
    }

    /// <summary>An SMS or MMS/RCS that failed or is still waiting was given as written by the contact.</summary>
    [Theory]
    [InlineData("1", " them : ")]
    [InlineData("", " them : ")]
    [InlineData("2", " me : ")]
    [InlineData("3", " me (draft) : ")]
    [InlineData("4", " me (sending) : ")]
    [InlineData("5", " me (NOT SENT) : ")]
    [InlineData("6", " me (sending) : ")]
    public void AMessageOfTheUserThatDidNotLeaveIsNeverTheContacts(string box, string who)
    {
        var fixture = Conversations();
        Queries(fixture)["content://sms"] = new JsonArray(new JsonObject { ["_id"] = "1", ["thread_id"] = "7", ["date"] = "1001", ["body"] = "text one", ["type"] = box, ["read"] = "1" });
        Queries(fixture)["content://mms"] = new JsonArray(new JsonObject { ["_id"] = "4", ["thread_id"] = "7", ["date"] = "2", ["msg_box"] = box, ["read"] = "1" });
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""[{"_id": "30", "mid": "4", "ct": "text/plain", "text": "text two"}]""");
        var body = Success(Call("messages", Json("""{"conversation": 7, "images": 0}"""), fixture));
        Assert.Contains(who + "text one", body);
        Assert.Contains(who + "text two", body);
    }

    private static JsonObject SameSecond(params int[] dates)
    {
        var fixture = Conversations();
        Queries(fixture)["content://mms"] = new JsonArray(dates.Select((date, id) => (JsonNode?)new JsonObject { ["_id"] = $"{id + 1}", ["thread_id"] = "7", ["date"] = $"{date}", ["msg_box"] = "1", ["read"] = "1" }).ToArray());
        Queries(fixture)["content://mms/part"] = new JsonArray(dates.Select((_, id) => (JsonNode?)new JsonObject { ["_id"] = $"{id + 30}", ["mid"] = $"{id + 1}", ["ct"] = "text/plain", ["text"] = $"photo{id + 1}." }).ToArray());
        return fixture;
    }

    private static string AllPages(int limit, JsonObject fixture, JsonObject args)
    {
        var (all, next) = ("", "");
        for (var page = 0; page < 20; page++)
        {
            var asked = args.DeepClone().AsObject();
            asked["limit"] = limit;
            if (next.Length > 0)
                asked["before"] = next;
            var body = Success(Call("messages", asked, fixture.DeepClone().AsObject()));
            all = body + "\n" + all;
            next = Regex.Match(body, "before=\"([^\"]+)\"").Groups[1].Value;
            if (next.Length == 0)
                return all;
        }
        throw new InvalidOperationException("the pages never end");
    }

    /// <summary>MMS/RCS are dated to the second and the next page started strictly before a date: the rest of a second cut
    /// by the page, or by its size whatever the limit, was on no page.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 0)]
    [InlineData(3, 0)]
    [InlineData(500, 25000)]
    public void EachMessageOfOneSecondIsOnOnePage(int limit, int length)
    {
        var fixture = SameSecond(9, 8, 5, 5, 5, 4);
        foreach (var part in Queries(fixture)["content://mms/part"]!.AsArray())
            part!["text"] = part["text"] + string.Concat(Enumerable.Repeat("long text ", length / 10));
        // An SMS of this very second, and one within it.
        Queries(fixture)["content://sms"] = JsonNode.Parse("""
            [{"_id": "3", "thread_id": "7", "date": "5000", "body": "text1.", "type": "1"}, {"_id": "4", "thread_id": "7", "date": "5000", "body": "text2.", "type": "1"},
             {"_id": "5", "thread_id": "7", "date": "5400", "body": "text3.", "type": "1"}]
            """);
        var all = AllPages(limit, fixture, Json("""{"conversation": 7, "images": 0}"""));
        Assert.All(new[] { "photo1.", "photo2.", "photo3.", "photo4.", "photo5.", "photo6.", "text1.", "text2.", "text3." }, text => Assert.Equal(1, Count(all, text)));
        // The oldest first, the same order whatever the pages.
        Assert.Equal(["photo6.", "photo3.", "photo4.", "photo5.", "text1.", "text2.", "text3.", "photo2.", "photo1."], Regex.Matches(all, @"(?:photo|text)\d\.").Select(m => m.Value));
    }

    /// <summary>The phone itself cuts the page (LIMIT): what it is asked must hold the rest of the second.</summary>
    [Theory]
    [InlineData("5000", "date<5000", "date<5")]
    [InlineData("5000#sms3", "(date<5000 OR date=5000 AND _id<3)", "date<6")]
    [InlineData("5000#mms3", "date<5000", "(date<5 OR date=5 AND _id<3)")]
    [InlineData("5400#sms3", "(date<5400 OR date=5400 AND _id<3)", "date<6")]
    public void TheNextPageAsksThePhoneForTheRestOfItsDate(string before, string sms, string mms)
    {
        var calls = QueryCalls(Call("messages", new JsonObject { ["conversation"] = 7, ["images"] = 0, ["before"] = before }, Conversations()));
        Assert.Equal("thread_id=7 AND " + sms, calls.First(c => c["uri"]!.ToString() == "content://sms")["where"]!.ToString());
        Assert.Equal("thread_id=7 AND " + mms, calls.First(c => c["uri"]!.ToString() == "content://mms")["where"]!.ToString());
        Assert.All(calls.Where(c => c["uri"]!.ToString() is "content://sms" or "content://mms"), c => Assert.StartsWith("date DESC, _id DESC LIMIT ", c["sort"]!.ToString()));
    }

    [Fact]
    public void EachConversationOfOneDateIsOnOnePage()
    {
        var fixture = Conversations();
        foreach (var row in Queries(fixture)[ThreadUri]!.AsArray())
            (row!["date"], row["message_count"]) = ("2000", "1");
        var all = AllPages(1, fixture, []);
        Assert.All(new[] { "[7]", "[8]", "[9]" }, thread => Assert.Equal(1, Count(all, thread)));
    }

    private static JsonObject ImageFixture(byte[] data)
    {
        var fixture = Conversations();
        Queries(fixture)["content://mms"] = JsonNode.Parse("""
            [{"_id": "2", "thread_id": "7", "date": "2", "msg_box": "1"}, {"_id": "3", "thread_id": "7", "date": "3", "msg_box": "1"}]
            """);
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""
            [{"_id": "21", "mid": "2", "ct": "image/jpeg"}, {"_id": "31", "mid": "3", "ct": "image/jpeg"}]
            """);
        fixture["exec_out"] = new JsonObject { ["content read --uri content://mms/part/"] = Convert.ToBase64String(data) };
        return fixture;
    }

    private static PixelBuffer Filled(int width, int height, byte r, byte g, byte b)
    {
        var picture = new PixelBuffer(width, height);
        picture.FillRect(0, 0, width, height, r, g, b);
        return picture;
    }

    [Theory]
    [InlineData(2, 0, 0)]
    [InlineData(2, 1, 1)]
    [InlineData(2, 2, 2)]
    [InlineData(1, 2, 1)]
    public void MessageImagesReadOnlySelectedRecentParts(int limit, int count, int expected)
    {
        var png = ImageChain.EncodePng(Filled(12, 6, 255, 0, 0));
        var result = Call("messages", new JsonObject { ["conversation"] = 7, ["images"] = count, ["limit"] = limit }, ImageFixture(png));
        Success(result);
        var reads = Commands(result).Where(command => command.StartsWith("content read", StringComparison.Ordinal)).ToList();
        var images = Blocks(result).Where(block => block["type"]?.ToString() == "image").ToList();
        Assert.Equal(expected, reads.Count);
        Assert.Equal(expected, images.Count);
        if (expected > 0)
        {
            Assert.EndsWith("/31", reads[0]);
            Assert.Contains("[image 1]", Text(result));
        }
        if (expected > 1)
        {
            Assert.EndsWith("/21", reads[1]);
            Assert.Contains("[image 2]", Text(result));
        }
        foreach (var block in images)
        {
            var decoded = NexusAndroid.Tests.Images.WebPTests.DecodeSent(Convert.FromBase64String(block["data"]!.ToString()));
            Assert.True(decoded.Width > 0 && decoded.Height > 0);
        }
    }

    [Fact]
    public void UnreadableMessageImageDoesNotDiscardThread()
    {
        var result = Call("messages", Json("""{"conversation": 7, "images": 1}"""), ImageFixture(Encoding.ASCII.GetBytes("not an image")));
        var body = Success(result);
        Assert.Contains("[unreadable image]", body);
        Assert.DoesNotContain(Blocks(result), block => block["type"]?.ToString() == "image");
    }

    /// <summary>JPEG with an APP1 Exif segment holding only the Orientation tag (0x0112, SHORT), inserted after SOI
    /// (and after the JFIF APP0 segment when present).</summary>
    private static byte[] WithExifOrientation(byte[] jpeg, int orientation)
    {
        Assert.True(jpeg[0] == 0xFF && jpeg[1] == 0xD8, "not a JPEG");
        var exif = new List<byte>();
        exif.AddRange("Exif\0\0"u8.ToArray());
        exif.AddRange([(byte)'I', (byte)'I', 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00]);  // little-endian TIFF, IFD0 at 8
        exif.AddRange([0x01, 0x00]);                                                 // one entry
        exif.AddRange([0x12, 0x01, 0x03, 0x00, 0x01, 0x00, 0x00, 0x00, (byte)orientation, 0x00, 0x00, 0x00]);
        exif.AddRange([0x00, 0x00, 0x00, 0x00]);                                     // no next IFD
        var length = exif.Count + 2;
        var segment = new List<byte> { 0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF) };
        segment.AddRange(exif);
        var position = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0)
            position = 4 + (jpeg[4] << 8 | jpeg[5]);
        return [.. jpeg[..position], .. segment, .. jpeg[position..]];
    }

    /// <summary>Source pixel shown at (x, y) of the upright image (ImageOps.exif_transpose), for a width × height source.</summary>
    private static (int X, int Y) Upright(int orientation, int x, int y, int width, int height) => orientation switch
    {
        2 => (width - 1 - x, y),                  // mirrored horizontally
        3 => (width - 1 - x, height - 1 - y),     // rotated 180°
        4 => (x, height - 1 - y),                 // mirrored vertically
        5 => (y, x),                              // transposed
        6 => (y, height - 1 - x),                 // rotated 90° clockwise
        7 => (width - 1 - y, height - 1 - x),     // transversed
        8 => (width - 1 - y, x),                  // rotated 90° counter-clockwise
        _ => (x, y),
    };

    private static (int R, int G, int B) Pixel(PixelBuffer picture, int x, int y)
    {
        var offset = (y * picture.Width + x) * 4;
        return (picture.Bgra[offset + 2], picture.Bgra[offset + 1], picture.Bgra[offset]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void MessagePhotoAppliesExifOrientation(int orientation)
    {
        var picture = Filled(64, 32, 255, 0, 0);
        picture.FillRect(32, 0, 64, 16, 0, 0, 255);
        picture.FillRect(0, 16, 32, 32, 0, 128, 0);
        picture.FillRect(32, 16, 64, 32, 255, 255, 0);
        var plain = ImageChain.EncodeLossyJpeg(picture, 95);
        var raw = ImageChain.Decode(plain);  // no EXIF yet: the stored pixels, JPEG artifacts included
        Assert.Equal((64, 32), (raw.Width, raw.Height));
        var source = WithExifOrientation(plain, orientation);
        var transposed = orientation >= 5;
        var (expectedWidth, expectedHeight) = transposed ? (raw.Height, raw.Width) : (raw.Width, raw.Height);
        var result = Call("messages", Json("""{"conversation": 7, "images": 1, "limit": 1}"""), ImageFixture(source));
        Success(result);
        var block = Blocks(result).First(b => b["type"]?.ToString() == "image");
        var actual = NexusAndroid.Tests.Images.WebPTests.DecodeSent(Convert.FromBase64String(block["data"]!.ToString()));
        Assert.Equal((expectedWidth, expectedHeight), (actual.Width, actual.Height));
        foreach (var (x, y) in new[] { (8, 8), (actual.Width - 8, 8), (8, actual.Height - 8), (actual.Width - 8, actual.Height - 8) })
        {
            var (sx, sy) = Upright(orientation, x, y, raw.Width, raw.Height);
            var expected = Pixel(raw, sx, sy);
            var found = Pixel(actual, x, y);
            var difference = Math.Max(Math.Abs(found.R - expected.R), Math.Max(Math.Abs(found.G - expected.G), Math.Abs(found.B - expected.B)));
            Assert.True(difference < 5, $"orientation {orientation} at ({x},{y}): {found} vs {expected}");
        }
    }

    private static string Base32(byte[] data)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new StringBuilder();
        for (var offset = 0; offset < data.Length; offset += 5)
        {
            var chunk = new byte[5];
            var count = Math.Min(5, data.Length - offset);
            Array.Copy(data, offset, chunk, 0, count);
            var bits = 0UL;
            foreach (var value in chunk)
                bits = bits << 8 | value;
            var characters = (count * 8 + 4) / 5;
            for (var i = 0; i < 8; i++)
                output.Append(i < characters ? alphabet[(int)(bits >> (35 - i * 5) & 31)] : '=');
        }
        return output.ToString();
    }

    [Fact]
    public void RcsGroupResolvesRealMembersWithoutOwner()
    {
        var fixture = Conversations();
        var group = Base32(Encoding.ASCII.GetBytes("\u001f+33612345678\u001fgroup")) + "@rcs.google.com";
        Queries(fixture)[CanonicalUri] = new JsonArray(new JsonObject { ["_id"] = "1", ["address"] = group });
        Queries(fixture)[ThreadUri] = JsonNode.Parse("""[{"_id": "7", "recipient_ids": "1", "date": "2000", "message_count": "2"}]""");
        Queries(fixture)["content://mms"] = JsonNode.Parse("""[{"_id": "3", "date": "2", "thread_id": "7", "msg_box": "1"}]""");
        Queries(fixture)["content://mms/addr"] = JsonNode.Parse("""
            [{"msg_id": "3", "type": "137", "address": "+33699999999"}, {"msg_id": "3", "type": "151", "address": "+33612345678"}]
            """);
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""[{"_id": "30", "mid": "3", "ct": "text/plain", "text": "group hello"}]""");
        var body = Success(Call("messages", Json("""{"conversation": 7, "images": 0}"""), fixture));
        Assert.Contains("RCS group", body);
        Assert.Contains("+33699999999", body);
        Assert.DoesNotContain("+33612345678", body);
    }

    /// <summary>The identifier Google Messages gives each RCS message, as read on a Fold on 2026-12-31 (made-up values).</summary>
    private static string Transaction(string name, string address = "sip:groupchat@rcs-conference.google.com;conference=x")
    {
        static byte[] Field(int number, byte[] value)
        {
            var size = new List<byte>();
            for (var left = value.Length; ; left >>= 7)
            {
                size.Add((byte)(left > 0x7F ? left & 0x7F | 0x80 : left));
                if (left <= 0x7F)
                    break;
            }
            return [(byte)(number << 3 | 2), .. size, .. value];
        }
        var group = Field(2, [.. Field(1, Encoding.ASCII.GetBytes("0123456789abcdef")), .. Field(2, Encoding.UTF8.GetBytes(name)), .. Field(4, Encoding.ASCII.GetBytes(address))]);
        return "proto:" + Convert.ToBase64String(Field(1, [.. Field(1, Encoding.ASCII.GetBytes("com.google.android.apps.messaging")), .. Field(2, Field(2, [.. group, 0x18, 0x96, 0x01]))])).TrimEnd('=');
    }

    [Fact]
    public void GroupNameIsReadInTheIdentifierOfAMessageAndNowhereElse()
    {
        Assert.Equal("Fête d’été", NexusAndroid.NativeEngine.GroupName(Transaction("Fête d’été")));
        Assert.Equal("two lines", NexusAndroid.NativeEngine.GroupName(Transaction("two\n lines\u202E")));
        Assert.Equal(101, NexusAndroid.NativeEngine.GroupName(Transaction(new string('a', 300)))!.Length);
        foreach (var none in new[] { "", "NULL", "proto:", "proto:!!", "T18c2", Transaction(""), Transaction("Alice", "tel:+33612345678"), Transaction("Alice")[6..] })
            Assert.Null(NexusAndroid.NativeEngine.GroupName(none));
        // Cut anywhere, it is refused or read, never an error.
        var whole = Transaction("Handball");
        for (var length = 0; length < whole.Length; length++)
            Assert.True(NexusAndroid.NativeEngine.GroupName(whole[..length]) is null or "Handball");
    }

    private static JsonObject NamedGroups(string contacts = "[]")
    {
        var fixture = Conversations();
        var group = Base32(Encoding.ASCII.GetBytes("\u001f+33612345678\u001fgroup")) + "@rcs.google.com";
        Queries(fixture)[CanonicalUri] = new JsonArray(new JsonObject { ["_id"] = "1", ["address"] = group }, new JsonObject { ["_id"] = "2", ["address"] = "+33699999999" });
        Queries(fixture)[ThreadUri] = JsonNode.Parse("""[{"_id": "7", "recipient_ids": "1", "date": "2000", "message_count": "2"}, {"_id": "8", "recipient_ids": "2", "date": "1000", "message_count": "2"}]""");
        Queries(fixture)["content://mms"] = new JsonArray(new JsonObject { ["_id"] = "3", ["date"] = "2", ["thread_id"] = "7", ["msg_box"] = "1", ["tr_id"] = Transaction("Handball du lundi") });
        Queries(fixture)["content://mms/addr"] = JsonNode.Parse("""[{"msg_id": "3", "type": "137", "address": "+33699999999"}]""");
        Queries(fixture)["content://mms/part"] = JsonNode.Parse("""[{"_id": "30", "mid": "3", "ct": "text/plain", "text": "group hello"}]""");
        Queries(fixture)["content://com.android.contacts/data/phones/filter/*"] = JsonNode.Parse(contacts);
        return fixture;
    }

    [Fact]
    public void RcsGroupIsListedUnderItsName() =>
        Assert.Contains("[7] RCS group \"Handball du lundi\", +33699999999", Success(Call("messages", new JsonObject(), NamedGroups())));

    [Theory]
    [InlineData("Handball du lundi")]
    [InlineData("handball DU lundi")]
    [InlineData("handball")]
    public void RcsGroupIsOpenedByItsName(string asked)
    {
        var body = Success(Call("messages", new JsonObject { ["contact"] = asked, ["images"] = 0 }, NamedGroups()));
        Assert.Contains("Conversation [7] with RCS group \"Handball du lundi\"", body);
        Assert.Contains("group hello", body);
    }

    [Theory]
    [InlineData("Handball du lundi", 7)]
    [InlineData("Handball", 8)]
    public void RcsGroupOfThatVeryNameComesBeforeAContactItIsOnlyAPartOf(string asked, int conversation)
    {
        var fixture = NamedGroups("""[{"display_name": "Paul Handball du lundi", "data1": "+33699999999"}]""");
        Assert.Contains($"Conversation [{conversation}]", Success(Call("messages", new JsonObject { ["contact"] = asked, ["images"] = 0 }, fixture)));
    }

    [Fact]
    public void UnknownNameIsStillRefusedBesideAGroup()
    {
        var result = Call("messages", new JsonObject { ["contact"] = "Alice" }, NamedGroups());
        Assert.True(IsError(result));
        Assert.Contains("No contact matches", Text(result));
    }

    // ------------------------------------------------------------------ lot of 2026-11-06

    [Theory]
    [InlineData("com.google.android.apps.messaging", false)]
    [InlineData("com.samsung.android.messaging", true)]
    public void ArchiveLabelOnlyForAppsThatUseTheProviderFlag(string smsApp, bool labelled)
    {
        var fixture = Conversations();
        fixture["shell"]!["get-role-holders"] = smsApp;
        var body = Success(Call("messages", Json("""{"limit": 5}"""), fixture));
        Assert.Equal(labelled, body.Contains("hidden in the app", StringComparison.Ordinal));
    }

    [Fact]
    public void ThreadReadsPartsAndAddressesOncePerPage()
    {
        var result = Call("messages", Json("""{"conversation": 7, "images": 0}"""), ImageFixture([1, 2, 3]));
        Success(result);
        Assert.Single(QueryCalls(result), call => call["uri"]!.ToString() == "content://mms/part");
        Assert.Single(QueryCalls(result), call => call["uri"]!.ToString() == "content://mms/addr");
        Assert.Contains(QueryCalls(result), call => call["uri"]!.ToString() == "content://mms/part" && call["where"]!.ToString() == "mid IN (3,2)");
    }

    [Fact]
    public void FilesListingKeepsNumbersApartFromTheCardMask()
    {
        var listing = NexusAndroid.NativeEngine.FilesListing("total 8\n-rwxrwx--- 1 u0_a335 media_rw 606901 2026-10-08 18:57 diplome.pdf\ndrwxrws--- 2 u0_a335 media_rw 3452 2026-10-07 20:13 carrefour\n");
        Assert.Equal("diplome.pdf · 593 KB · 2026-10-08 18:57\ncarrefour · folder · 2026-10-07 20:13", listing);
        Assert.DoesNotContain("masked", NexusAndroid.NativeSafety.Mask(listing));
    }

    [Fact]
    public void MenuOpeningOnADescriptionOnlyIconIsVerifiedOnce()
    {
        const string package = "com.example.app";
        var fixture = DraftFixture(package);
        var icon = $"<node text='' content-desc='Plus' package='{package}' class='android.widget.ImageButton' bounds='[900,100][1000,200]' clickable='true' enabled='true'/>";
        fixture["xml"] = $"<hierarchy>{icon}</hierarchy>";
        fixture["xml_after_input"] = $"<hierarchy>{icon}<node text='Informations' package='{package}' class='android.widget.TextView' bounds='[500,300][1000,400]' clickable='true' enabled='true'/></hierarchy>";
        var result = FixtureDriver.Call(new JsonObject { ["tool"] = "act", ["args"] = Json("""{"steps": [{"do": "tap", "target": "[1]"}]}"""), ["fixture"] = fixture }, [("look", new JsonObject())]);
        var body = Text(result);
        Assert.Contains("✓ tap", body);
        Assert.DoesNotContain("✗", body);
        Assert.DoesNotContain("~ tap", body);
    }

    // ------------------------------------------------------------------ unnamed containers

    [Theory]
    [InlineData("Bloquer et signaler comme spam", false)]
    [InlineData("", true)]
    [InlineData("Envoyer", true)]
    // The attachments of Google Messages: the name goes a little past the round button that holds it.
    [InlineData("Galerie", false, "[20,480][580,610]")]
    [InlineData("Envoyer", true, "[20,480][580,610]")]
    // A count on its corner is no name.
    [InlineData("3", true, "[20,480][580,610]")]
    // Its middle outside, it names something else.
    [InlineData("Galerie", true, "[20,590][580,800]")]
    public void UnnamedContainerIsJudgedOnTheLabelDrawnInside(string inner, bool needsAccord, string place = "[20,520][580,580]")
    {
        const string package = "com.google.android.apps.messaging";
        var fixture = DraftFixture(package);
        var child = inner.Length > 0 ? $"<node text='{inner}' package='{package}' class='android.widget.TextView' bounds='{place}' enabled='true'/>" : "";
        fixture["xml"] = $"<hierarchy><node text='' package='{package}' class='android.view.View' bounds='[0,500][600,600]' clickable='true' enabled='true'>{child}</node></hierarchy>";
        var result = FixtureDriver.Call(new JsonObject { ["tool"] = "act", ["args"] = Json("""{"steps": [{"do": "tap", "target": "[1]"}]}"""), ["fixture"] = fixture }, [("look", new JsonObject())]);
        var body = Text(result);
        Assert.True(needsAccord == Regex.IsMatch(body, "accord=[a-f0-9]{48}"), body);
        Assert.Equal(!needsAccord, Commands(result).Any(command => command.Contains("tap", StringComparison.Ordinal) && command.Contains("input", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ drafts

    private static JsonObject DraftFixture(string package = "com.example.sms", string body = "draft text")
    {
        var fixture = Conversations();
        fixture["shell"]!["get-role-holders"] = package;
        fixture["shell"]!["am start"] = "Status: ok";
        fixture["state"] = $"mCurrentFocus=Window{{token u0 {package}/.Main}}\nmWakefulness=Awake\nisKeyguardShowing=false";
        fixture["xml"] = $"<hierarchy><node text='{body}' package='{package}' resource-id='compose' class='android.widget.EditText' bounds='[0,0][200,100]' editable='true' enabled='true'/><node text='Send' package='{package}' resource-id='send_button' class='android.widget.Button' bounds='[200,0][300,100]' clickable='true' enabled='true'/></hierarchy>";
        return fixture;
    }

    [Fact]
    public void DraftConversationUsesRoleSmsAndReturnsRealAgreementWithoutSend()
    {
        var result = Call("draft", Json("""{"to": "[7]", "text": "draft text"}"""), DraftFixture());
        var body = Success(result);
        var starts = Commands(result).Where(command => command.Contains("'am' 'start'", StringComparison.Ordinal)).ToList();
        Assert.Single(starts);
        Assert.Contains("'smsto:+33612345678'", starts[0]);
        Assert.Contains("'-p' 'com.example.sms'", starts[0]);
        Assert.Contains("exact text read back", body);
        Assert.Matches(new Regex("accord=[a-f0-9]{48}"), body);
        Assert.DoesNotContain(Commands(result), command => command.Contains("'input' 'tap'", StringComparison.Ordinal));
    }

    [Fact]
    public void GroupDraftRefusedBeforeLaunch()
    {
        var fixture = DraftFixture();
        Queries(fixture)[ThreadUri]![0]!["recipient_ids"] = "1 2";
        var result = Call("draft", Json("""{"to": "[7]", "text": "draft text"}"""), fixture);
        Assert.True(IsError(result));
        Assert.Contains("Group conversation", Text(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("fr", "0612345678", "33612345678")]
    [InlineData("be", "0470123456", "32470123456")]
    [InlineData("it", "0612345678", "390612345678")]
    [InlineData("hu", "0612345678", "3612345678")]
    [InlineData("", "+447123456789", "447123456789")]
    [InlineData("", "0033612345678", "33612345678")]
    public void WhatsappUsesSimMetadataNotGuessedCountry(string country, string number, string expected)
    {
        var fixture = DraftFixture("com.whatsapp");
        fixture["shell"]!["getprop gsm.sim.operator.iso-country"] = country;
        var result = Call("draft", new JsonObject { ["to"] = number, ["text"] = "draft text", ["app"] = "whatsapp" }, fixture);
        Success(result);
        Assert.Contains(Commands(result), command => command.Contains($"https://wa.me/{expected}?text=draft%20text", StringComparison.Ordinal));
    }

    [Fact]
    public void WhatsappUnknownSimNationalNumberRefusedBeforeLaunch()
    {
        var fixture = DraftFixture("com.whatsapp");
        fixture["shell"]!["getprop gsm.sim.operator.iso-country"] = "";
        var result = Call("draft", Json("""{"to": "0612345678", "text": "draft text", "app": "whatsapp"}"""), fixture);
        Assert.True(IsError(result));
        Assert.Contains("SIM card country unknown", Text(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("wrong package")]
    [InlineData("wrong text")]
    [InlineData("locked")]
    public void DraftNeverConfirmsUnreadOrWrongAppText(string mode)
    {
        var fixture = DraftFixture(body: mode == "wrong text" ? "wrong" : "draft text");
        if (mode == "wrong package")
            fixture["state"] = fixture["state"]!.ToString().Replace("com.example.sms", "com.wrong.app");
        else if (mode == "locked")
            fixture["state"] = fixture["state"]!.ToString().Replace("isKeyguardShowing=false", "isKeyguardShowing=true");
        var body = Success(Call("draft", Json("""{"to": "36179", "text": "draft text"}"""), fixture));
        Assert.Contains("Nothing sent", body);
        Assert.DoesNotContain("accord=", body);
        Assert.DoesNotContain("exact text read back", body);
    }

    [Fact]
    public void DraftWakesADozingTrustedPhoneInsteadOfCallingItLocked()
    {
        // Screen off on a trusted Wi-Fi: lock screen shown and trust reported only once the phone is awake.
        var fixture = DraftFixture();
        var awake = fixture["state"]!.ToString();
        fixture["state"] = awake.Replace("mWakefulness=Awake", "mWakefulness=Dozing").Replace("isKeyguardShowing=false", "isKeyguardShowing=true");
        fixture["shell"]!["dumpsys trust"] = "(current): deviceLocked=1";
        fixture["trust_after_input"] = "(current): deviceLocked=0";
        fixture["state_after_input"] = awake;
        var result = Call("draft", Json("""{"to": "[7]", "text": "draft text"}"""), fixture);
        var body = Success(result);
        Assert.DoesNotContain("phone locked", body);
        Assert.Contains("exact text read back", body);
        Assert.Contains(Commands(result), command => command.Contains("KEYCODE_WAKEUP", StringComparison.Ordinal));
        Assert.Contains(Commands(result), command => command.Contains("dismiss-keyguard", StringComparison.Ordinal));
    }

    [Fact]
    public void LookWaitsForTheAppToRedrawAfterLiftingATrustedLock()
    {
        // Fold, 2026-11-24: screen off on a trusted place, Gmail's tree empty on the first reads after waking; look
        // answered an empty list, no image, as done. It now waits for the app to redraw.
        var fixture = DraftFixture();
        var awake = fixture["state"]!.ToString();
        fixture["state"] = awake.Replace("mWakefulness=Awake", "mWakefulness=Dozing").Replace("isKeyguardShowing=false", "isKeyguardShowing=true");
        fixture["shell"]!["dumpsys trust"] = "(current): deviceLocked=1";
        fixture["trust_after_input"] = "(current): deviceLocked=0";
        fixture["state_after_input"] = awake;
        fixture["empty_reads_after_input"] = 3;
        var result = Call("look", new JsonObject(), fixture);
        var body = Success(result);
        Assert.Contains("Send", body);
        Assert.DoesNotContain("Nothing readable", body);
        Assert.Contains(Commands(result), command => command.Contains("dismiss-keyguard", StringComparison.Ordinal));
    }

    [Fact]
    public void LookSaysWhenNothingIsReadableInsteadOfAnEmptyAnswer()
    {
        var fixture = DraftFixture();
        fixture["xml"] = "<hierarchy/>";
        var body = Success(Call("look", new JsonObject(), fixture));
        Assert.Contains("Nothing readable", body);
    }

    [Fact]
    public void DraftLeavesAPhoneThatNeedsItsCodeLocked()
    {
        var fixture = DraftFixture();
        fixture["state"] = fixture["state"]!.ToString().Replace("mWakefulness=Awake", "mWakefulness=Dozing").Replace("isKeyguardShowing=false", "isKeyguardShowing=true");
        fixture["shell"]!["dumpsys trust"] = "(current): deviceLocked=1";
        var result = Call("draft", Json("""{"to": "[7]", "text": "draft text"}"""), fixture);
        var body = Success(result);
        Assert.Contains("phone locked", body);
        Assert.DoesNotContain(Commands(result), command => command.Contains("dismiss-keyguard", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ notifications

    private static string Notice(string package, long when, string title, string body, bool ongoing = false) =>
        $"\n    NotificationRecord(pkg={package} id=1 flags={(ongoing ? "ONGOING_EVENT" : "0")} when={when})\n" +
        $"      extras={{\n        android.title=String ({title})\n        android.text=String (short)\n" +
        $"        android.bigText=String ({body})\n      }}\n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NotificationsOnlyActiveSortedMultilinePlusArchive(bool all)
    {
        var dump = "  Notification List:" + Notice("com.old", 1000000000000, "old title", "old body");
        dump += Notice("com.new", 2000000000000, "new title", "first line\nsecond line");
        dump += Notice("com.service", 2000000000001, "service", "running", true);
        dump += "\n  mArchive=Archive\n    StatusBarNotification(pkg=com.dismissed id=1)\n    StatusBarNotification(pkg=com.dismissed id=2)";
        dump += Notice("com.stale", 2000000000002, "stale title", "stale body");
        var result = Call("notifications", new JsonObject { ["all"] = all }, new JsonObject { ["shell"] = new JsonObject { ["dumpsys notification"] = dump } });
        var body = Success(result);
        Before(body, "com.new", "com.old");
        Assert.Contains("first line second line", body);
        Assert.DoesNotContain("com.stale", body);
        Assert.Contains("Recently dismissed", body);
        Assert.Contains("com.dismissed ×2", body);
        Assert.Equal(all, body.Contains("com.service", StringComparison.Ordinal));
    }

    [Fact]
    public void NotificationTitleProtectsMultilineNumericAndAlphanumericCodes()
    {
        var dump = "  Notification List:" + Notice("com.example", 2000000000000, "Verification", "first line\n482913\nA7K9P2");
        var body = Success(Call("notifications", new JsonObject(), new JsonObject { ["shell"] = new JsonObject { ["dumpsys notification"] = dump } }));
        Assert.DoesNotContain("482913", body);
        Assert.DoesNotContain("A7K9P2", body);
        Assert.Contains("first line", body);
    }

    [Theory]
    [InlineData("Tracking code", "48291 Locker 12", "48291")]
    [InlineData("Shop", "Order code 48291 Locker 7", "48291")]
    [InlineData("Shop", "Use reference code 482913 to reset your account", "482913")]
    [InlineData("Order code", "AB-2024-4829", "2024")]
    [InlineData("Confirm it's you", "TT-POC-2025-BLPINE-042", "2025")]
    [InlineData("Tracking code", "TT-POC-2025-BLPINE-042", "")]
    // A code word cut the account in pieces, whose end was then shown.
    [InlineData("Recovery key", "FR76 3000 6000 0112 3456 7890 189", "189")]
    [InlineData("Recovery key", "4111 1111 1111 1111", "1111")]
    public void AParcelCodeIsHiddenInANotificationUnlessItsFormIsAReference(string title, string text, string code)
    {
        var body = Success(Call("notifications", new JsonObject(), new JsonObject { ["shell"] = new JsonObject { ["dumpsys notification"] = "  Notification List:" + Notice("com.example", 2000000000000, title, text) } }));
        Assert.Contains(title, body);
        if (code.Length > 0)
            Assert.DoesNotContain(code, body);
        else
            Assert.Contains(text, body);
    }

    // ------------------------------------------------------------------ apps

    [Fact]
    public void RestoreResolvesPackagesHiddenForUser()
    {
        var fixture = Json("""{"shell": {"pm list packages -u": "package:com.example.hidden\n", "install-existing": "Package com.example.hidden installed for user: 0"}}""");
        var result = Call("apps", Json("""{"action": "restore", "app": "com.example.hidden"}"""), fixture);
        Assert.Contains("installed", Success(result));
        Assert.Contains(Commands(result), command => command.Contains("'install-existing'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("com.android.adbd")]
    [InlineData("com.samsung.android.providers.context")]
    [InlineData("android")]
    public void ExactCorePackagesCannotBeStoppedOrRemoved(string package)
    {
        var result = Call("apps", new JsonObject { ["action"] = "stop", ["app"] = package }, new JsonObject { ["shell"] = new JsonObject { ["pm list packages"] = $"package:{package}\n" } });
        Assert.True(IsError(result));
        Assert.Contains("Core system", Text(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'force-stop'", StringComparison.Ordinal));
    }

    [Fact]
    public void SystemMembershipUsesWholePackageNotSubstring()
    {
        var fixture = Json("""{"shell": {"pm list packages -s": "package:com.example.app.extra\n", "pm list packages": "package:com.example.app\n", "pm uninstall": "Success"}}""");
        var result = Call("apps", Json("""{"action": "uninstall", "app": "com.example.app", "confirm": true}"""), fixture);
        Success(result);
        var command = Commands(result).First(c => c.Contains("'uninstall'", StringComparison.Ordinal));
        Assert.DoesNotContain("'--user'", command);
    }

    // ------------------------------------------------------------------ logs

    private static string LogLine(string message, int pid = 321, string tag = "AndroidRuntime", string time = "13:00:00.000") =>
        $"2026-10-29 {time} {pid} 321 E {tag}: {message}\n";

    private static JsonObject Logcat(string raw) => new() { ["shell"] = new JsonObject { ["logcat"] = raw } };

    [Fact]
    public void DeadProtectedCrashHidesDetailsKeepsExceptionAndOwnFrames()
    {
        const string package = "com.revolut.revolut";
        var raw = LogLine("FATAL EXCEPTION: main") + LogLine($"Process: {package}, PID: 321");
        raw += LogLine("java.lang.IllegalStateException: SyntheticAccountBalance");
        raw += LogLine($"    at {package}.Main.fail(Main.java:42)");
        raw += LogLine("    at android.app.Activity.run(Activity.java:90)");
        var body = Success(Call("logs", new JsonObject(), Logcat(raw)));
        Assert.Contains("IllegalStateException", body);
        Assert.Contains("Main.fail", body);
        Assert.DoesNotContain("SyntheticAccountBalance", body);
        Assert.DoesNotContain("Activity.run", body);
    }

    [Fact]
    public void RecentProtectedDeadPidNeverLeaksFollowingLines()
    {
        var raw = LogLine("Process: com.revolut.revolut, PID: 321");
        raw += LogLine("SyntheticAccountBalance") + LogLine("ordinary app", pid: 999);
        var body = Success(Call("logs", Json("""{"kind": "recent"}"""), Logcat(raw)));
        Assert.Contains("ordinary app", body);
        Assert.DoesNotContain("SyntheticAccountBalance", body);
    }

    [Theory]
    [InlineData("2h", "2026-10-29 11:30:00.000")]
    [InlineData("13:05", "2026-10-29 13:05:00.000")]
    [InlineData("10-28 14:03", "2026-10-28 14:03:00.000")]
    public void LogsSinceUsesPhoneClockAndSinceNotLineCount(string since, string stamp)
    {
        var raw = LogLine("old", time: "11:00:00.000") + LogLine("new", time: "13:20:00.000");
        var result = Call("logs", new JsonObject { ["kind"] = "recent", ["since"] = since }, new JsonObject { ["shell"] = new JsonObject { ["date +%Y"] = "2026-10-29 13:30:00", ["logcat"] = raw } });
        var body = Success(result);
        Assert.Contains(Commands(result), command => command.Contains($"'-t' '{stamp}'", StringComparison.Ordinal));
        if (since != "10-28 14:03")
        {
            Assert.DoesNotContain("old", body);
            Assert.Contains("new", body);
        }
    }

    /// <summary>A time or a day without its year is the last one the clock showed: asked just after midnight (or in
    /// January), it lies in the past, never later today, where nothing could be found.</summary>
    [Theory]
    [InlineData("2026-10-29 00:10:00", "23:50", "2026-10-28 23:50:00.000")]
    [InlineData("2026-01-02 08:00:00", "12-31 23:00", "2025-12-31 23:00:00.000")]
    [InlineData("2026-10-29 13:30:00", "13:30", "2026-10-29 13:30:00.000")]
    public void LogsSinceATimeAloneIsNeverInTheFuture(string phoneClock, string since, string stamp)
    {
        var result = Call("logs", new JsonObject { ["kind"] = "recent", ["since"] = since }, new JsonObject { ["shell"] = new JsonObject { ["date +%Y"] = phoneClock, ["logcat"] = LogLine("line") } });
        Success(result);
        Assert.Contains(Commands(result), command => command.Contains($"'-t' '{stamp}'", StringComparison.Ordinal));
    }

    [Fact]
    public void LogsInvalidSinceNeverReadsLogBuffer()
    {
        var result = Call("logs", Json("""{"since": "yesterday maybe"}"""), new JsonObject());
        Assert.True(IsError(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'logcat'", StringComparison.Ordinal));
    }

    [Fact]
    public void LogsRecentAppFilterUsesStartProcPidNotJustPackageText()
    {
        var raw = LogLine("Start proc 123:com.example.app/u0a100", pid: 1, tag: "ActivityManager");
        raw += LogLine("actual selected log", pid: 123) + LogLine("other app", pid: 999);
        var result = Call("logs", Json("""{"kind": "recent", "app": "com.example.app"}"""), new JsonObject { ["shell"] = new JsonObject { ["pm list packages"] = "package:com.example.app\n", ["logcat"] = raw } });
        var body = Success(result);
        Assert.Contains("actual selected log", body);
        Assert.DoesNotContain("other app", body);
    }

    /// <summary>The search read the line already cut to 1,000 characters: words further on, or across the cut, were
    /// answered "0 line", as if the error were not in the log.</summary>
    [Theory]
    [InlineData(100)]
    [InlineData(935)] // across the cut, the time, the pid and the tag included
    [InlineData(950)]
    [InlineData(2500)]
    public void LogsRecentFindsWordsAnywhereInALongLine(int before)
    {
        var raw = LogLine("ordinary line") + LogLine(new string('x', before) + " disk quota exceeded " + new string('y', 1500));
        var body = Success(Call("logs", Json("""{"kind": "recent", "query": "Disk Quota Exceeded"}"""), Logcat(raw)));
        Assert.Contains("disk quota exceeded", body);
        Assert.Contains("Last 1 log line(s)", body);
        Assert.DoesNotContain("ordinary line", body);
        Assert.InRange(body.Length, 1, 1400);
    }

    [Fact]
    public void ALongLogLineIsNeverCutInsideAnEmoji()
    {
        for (var before = 0; before < 4; before++)
        {
            var line = new string('x', before) + string.Concat(Enumerable.Repeat("😀", 900)) + "needle" + string.Concat(Enumerable.Repeat("😀", 900));
            foreach (var at in new[] { 0, line.IndexOf("needle", StringComparison.Ordinal) })
            {
                var excerpt = NativeEngine.LogExcerpt(line, at, 6);
                Assert.InRange(excerpt.Length, 900, 1000);
                Assert.Equal(excerpt, System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(excerpt)));
                Assert.Equal(at > 0, excerpt.Contains("needle", StringComparison.Ordinal));
            }
        }
    }

    /// <summary>40 lines were announced and 29 given: the AI took a part of the log for all of it.</summary>
    [Fact]
    public void LogsRecentSaysHowManyLinesItReallyGives()
    {
        var raw = string.Concat(Enumerable.Range(0, 40).Select(i => LogLine($"entry-{i:D2} " + new string('x', 1500))));
        var body = Success(Call("logs", Json("""{"kind": "recent", "lines": 40}"""), Logcat(raw)));
        var given = Count(body, "entry-");
        Assert.InRange(given, 20, 39);
        Assert.Contains($"Last {given} log line(s)", body);
        Assert.Contains($"[{40 - given} older left out", body);
        Assert.Contains("entry-39", body);
        Assert.DoesNotContain("entry-00", body);
    }

    [Fact]
    public void AnrsMergeDropboxAndEventsWithoutRevealingProtectedReason()
    {
        const string drop = "2026-10-29 13:00:25 data_app_anr (text, 123 bytes)\nProcess: com.revolut.revolut\nPID: 321\nSubject: SyntheticAccountBalance\n";
        var anrEvent = LogLine("[0,321,com.revolut.revolut,1,SyntheticAccountBalance]", tag: "am_anr", time: "13:00:20.000");
        var body = Success(Call("logs", Json("""{"kind": "anr"}"""), new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = drop, ["logcat"] = anrEvent } }));
        Assert.Equal(1, Count(body, "com.revolut.revolut"));
        Assert.DoesNotContain("SyntheticAccountBalance", body);
        Assert.Contains("reason not shown", body);
    }

    /// <summary>grep ends with 1 when it finds nothing: with no freeze recorded, the whole call failed.</summary>
    [Fact]
    public void NoFreezeRecordedIsAnAnswer()
    {
        var result = Call("logs", Json("""{"kind": "anr"}"""), new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = "", ["logcat"] = "" } });
        Success(result);
        Assert.Contains("; done; true", Assert.Single(Commands(result), c => c.Contains("dumpsys dropbox", StringComparison.Ordinal)));
    }

    /// <summary>An app started again that freezes again within the minute: two ANRs, the first was the only one told.</summary>
    [Fact]
    public void AnrsOfTwoProcessesOfOneAppAreBothGiven()
    {
        var events = LogLine("[0,321,com.example.app,1,first freeze]", tag: "am_anr", time: "13:00:00.000") + LogLine("[0,654,com.example.app,1,second freeze]", tag: "am_anr", time: "13:00:40.000");
        const string drop = "2026-10-29 13:00:00 data_app_anr (text, 123 bytes)\nProcess: com.example.app\nPID: 321\nSubject: first freeze\n";
        foreach (var dropped in new[] { "", drop })
        {
            var body = Success(Call("logs", Json("""{"kind": "anr"}"""), new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = dropped, ["logcat"] = events } }));
            Assert.Equal(1, Count(body, "first freeze"));
            Assert.Equal(1, Count(body, "second freeze"));
        }
    }

    /// <summary>One entry of the drop box stood for every freeze within the minute.</summary>
    [Theory]
    [InlineData("321", "321", true)]
    [InlineData("321", "654", false)]
    [InlineData("321", "654", true)]
    public void AnEntryOfTheDropBoxStandsForOneFreezeOnly(string first, string second, bool pid)
    {
        var events = LogLine($"[0,{first},com.example.app,1,first freeze]", tag: "am_anr", time: "13:00:00.000") + LogLine($"[0,{second},com.example.app,1,second freeze]", tag: "am_anr", time: "13:00:40.000");
        foreach (var (at, kept, other) in new[] { ("13:00:02", "first freeze", "second freeze"), ("13:00:41", "second freeze", "first freeze") })
        {
            var drop = $"2026-10-29 {at} data_app_anr (text, 123 bytes)\nProcess: com.example.app\n" + (pid ? $"PID: {(kept == "first freeze" ? first : second)}\n" : "") + $"Subject: {kept}\n";
            var body = Success(Call("logs", Json("""{"kind": "anr"}"""), new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = drop, ["logcat"] = events } }));
            Assert.Equal(1, Count(body, kept));
            Assert.Contains($"{at} com.example.app", body);
            Assert.Equal(1, Count(body, other));
        }
    }

    /// <summary>The nearest freeze passed for the one of the drop box, whatever its reason and even when it came later: it was hidden.
    /// In doubt both are given.</summary>
    [Theory]
    [InlineData("reason A", "reason B", "13:00:25", "reason A", "", 1, 1)]
    [InlineData("reason A", "reason B", "13:00:25", "reason A", "13:00:30", 0, 1)]
    [InlineData("reason A", "reason B", "13:00:45", "reason A", "", 1, 1)]
    // The same reason twice: the later one is not in the drop box yet.
    [InlineData("reason B", "reason B", "13:00:25", "reason B", "13:00:30", 0, 1)]
    [InlineData("reason B", "reason B", "13:00:25", "reason B", "", 0, 2)]
    [InlineData("reason A", "reason B", "13:00:40", "reason B", "13:00:40", 0, 1)]
    // No reason in the drop box: nothing says which freeze it tells.
    [InlineData("reason A", "reason B", "13:00:41", "", "", 1, 1)]
    public void AFreezeIsNeverHiddenByTheEntryOfAnother(string first, string second, string at, string subject, string since, int a, int b)
    {
        var events = LogLine($"[0,321,com.example.app,1,{first}]", tag: "am_anr", time: "13:00:00.000") + LogLine($"[0,321,com.example.app,1,{second}]", tag: "am_anr", time: "13:00:40.500");
        var drop = $"2026-10-29 {at} data_app_anr (text, 123 bytes)\nProcess: com.example.app\nPID: 321\n" + (subject.Length > 0 ? $"Subject: {subject}\n" : "");
        var args = new JsonObject { ["kind"] = "anr", ["since"] = since.Length > 0 ? "2026-10-29 " + since : "" };
        var body = Success(Call("logs", args, new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = drop, ["logcat"] = events } }));
        Assert.Equal((a, b), (Count(body, "reason A"), Count(body, "reason B")));
    }

    [Fact]
    public void AnrsFindWordsAnywhereInALongReason()
    {
        var anrEvent = LogLine("[0,321,com.example.app,1," + new string('x', 1500) + " slow disk quota]", tag: "am_anr");
        var body = Success(Call("logs", Json("""{"kind": "anr", "query": "Disk Quota"}"""), new JsonObject { ["shell"] = new JsonObject { ["dumpsys dropbox"] = "", ["logcat"] = anrEvent } }));
        Assert.Contains("disk quota", body);
        Assert.InRange(body.Length, 1, 1400);
    }

    [Fact]
    public void RepeatedCrashesGroupWithoutLosingCount()
    {
        var raw = new StringBuilder();
        foreach (var time in new[] { "13:00:00.000", "13:05:00.000" })
        {
            raw.Append(LogLine("FATAL EXCEPTION: main", time: time)).Append(LogLine("Process: com.example.app, PID: 321", time: time));
            raw.Append(LogLine("java.lang.IllegalStateException: broken", time: time));
        }
        var body = Success(Call("logs", new JsonObject(), Logcat(raw.ToString())));
        Assert.Contains("Repeated 2 time(s)", body);
        Assert.Equal(1, Count(body, "IllegalStateException"));
    }

    [Fact]
    public void CrashFilterAcceptsUninstalledFullPackage()
    {
        var raw = LogLine("FATAL EXCEPTION: main") + LogLine("Process: org.gone.app, PID: 321");
        raw += LogLine("java.lang.IllegalStateException: broken");
        var result = Call("logs", Json("""{"app": "org.gone.app"}"""), Logcat(raw));
        Assert.Contains("org.gone.app", Success(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'pm' 'list'", StringComparison.Ordinal));
    }

    [Fact]
    public void ProtectedNativeKeepsSignalAndAppBacktraceOnly()
    {
        var raw = LogLine("*** *** *** ***", tag: "DEBUG");
        raw += LogLine("pid: 123, tid: 123, name: Main >>> com.revolut.revolut <<<", tag: "DEBUG");
        raw += LogLine("signal 6 (SIGABRT), code -1 (SI_QUEUE), fault addr --------", tag: "DEBUG");
        raw += LogLine("Abort message: SyntheticAccountBalance", tag: "DEBUG");
        raw += LogLine("    #00 pc 000000000001aabb /apex/com.android.runtime/lib64/bionic/libc.so", tag: "DEBUG");
        raw += LogLine("    #01 pc 000000000002aabb /data/app/com.revolut.revolut/lib/arm64/libapp.so (CrashHere+4)", tag: "DEBUG");
        var body = Success(Call("logs", new JsonObject(), Logcat(raw)));
        Assert.Contains("signal 6 (SIGABRT)", body);
        Assert.Contains("libapp.so", body);
        Assert.Contains("pid 123", body);
        Assert.DoesNotContain("libc.so", body);
        Assert.DoesNotContain("SyntheticAccountBalance", body);
    }

    [Fact]
    public void DeepApplicationFrameSurvivesFrameworkNoise()
    {
        var raw = LogLine("FATAL EXCEPTION: main") + LogLine("Process: com.example.app, PID: 321");
        raw += LogLine("java.lang.IllegalStateException: broken");
        raw += string.Concat(Enumerable.Range(0, 20).Select(index => LogLine($"    at android.app.Activity.method{index}(Activity.java:90)")));
        raw += LogLine("    at com.example.app.Main.crashed(Main.kt:42)");
        var body = Success(Call("logs", new JsonObject(), Logcat(raw)));
        Assert.Contains("Main.crashed(Main.kt:42)", body);
        Assert.Equal(1, Count(body, "Activity.method"));
    }

    // ------------------------------------------------------------------ launch

    public static TheoryData<string> RiskyIntents => new()
    {
        """{"action": "android.intent.action.CALL_PRIVILEGED", "data": "tel:123"}""",
        """{"action": "android.intent.action.RESPOND_VIA_MESSAGE", "data": "smsto:123"}""",
        """{"action": "org.vendor.intent.action.WIPE_DATA"}""",
        """{"action": "android.intent.action.UNINSTALL_PACKAGE", "data": "package:com.example.app"}""",
        """{"data": "https://checkout.stripe.com/pay/test"}""",
        """{"data": "https://www.paypal.com/checkoutnow/session"}""",
        """{"data": "upi://pay?pa=somewhere"}""",
        """{"action": "android.intent.action.VIEW", "extras": {"auto_send": false}}""",
    };

    [Theory, MemberData(nameof(RiskyIntents))]
    public void RiskyIntentsRequireApprovalBeforeResolutionOrLaunch(string arguments)
    {
        var result = Call("launch", Json(arguments), new JsonObject());
        Assert.True(IsError(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal) || command.Contains("'resolve-activity'", StringComparison.Ordinal));
        Assert.True(Text(result).Contains("Confirmation required", StringComparison.Ordinal) || Text(result).Contains("accord=", StringComparison.Ordinal), Text(result));
    }

    [Fact]
    public void PlainSmsComposeIsReversibleAndNeedsNoSendAgreement()
    {
        var fixture = DraftFixture();
        fixture["shell"]!["resolve-activity"] = "com.example.sms/.Main";
        fixture["shell"]!["query-activities"] = "com.example.sms/.Main";
        var result = Call("launch", Json("""{"action": "android.intent.action.SENDTO", "data": "smsto:123", "then": "none"}"""), fixture);
        Assert.Contains("foreground read back", Success(result));
        Assert.Contains(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal));
    }

    [Fact]
    public void AppLaunchStartsTheResolvedLauncherComponent()
    {
        var fixture = DraftFixture("com.example.clock");
        fixture["shell"]!["list packages"] = "package:com.example.clock";
        fixture["shell"]!["resolve-activity"] = "priority=0 preferredOrder=0\ncom.example.clock/.ClockPackage";
        fixture["shell"]!["query-activities"] = "com.example.clock/.ClockPackage";
        var result = Call("launch", Json("""{"app": "com.example.clock", "then": "none"}"""), fixture);
        var start = Assert.Single(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal));
        Assert.Contains("'-n' 'com.example.clock/.ClockPackage'", start);
        Assert.DoesNotContain("'-p'", start);
    }

    [Fact]
    public void ProtectedCandidateBlocksIntentBeforeLaunch()
    {
        var fixture = Json("""{"shell": {"resolve-activity": "com.example.app/.Main", "query-activities": "com.example.app/.Main\ncom.revolut.revolut/.Main"}}""");
        var result = Call("launch", Json("""{"data": "https://ordinary.example/path"}"""), fixture);
        Assert.True(IsError(result));
        Assert.Contains("protected", Text(result));
        Assert.DoesNotContain(Commands(result), command => command.Contains("'am' 'start'", StringComparison.Ordinal));
    }
}
