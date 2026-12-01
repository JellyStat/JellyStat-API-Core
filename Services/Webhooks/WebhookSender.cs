using Jellystat_API_Core.Services.API;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Jellystat_API_Core.Services.Webhooks
{
    public interface IWebhookSender
    {
        /// <summary>Posts one event to one webhook. Never throws for delivery failures; the result says what happened.</summary>
        Task<WebhookDeliveryResult> SendAsync(Data.Schema.Webhooks webhook, WebhookEvent evt, CancellationToken cancellationToken = default);
    }

    public partial class WebhookSender : IWebhookSender
    {
        public const string HttpClientName = "Webhooks";
        public const string SignatureHeader = "X-Jellystat-Signature";
        public const string EventHeader = "X-Jellystat-Event";

        public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        // Discord rejects explicit nulls in embeds
        private static readonly JsonSerializerOptions DiscordJsonOptions = new(JsonOptions)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_.]+)\s*\}\}")]
        private static partial Regex TokenPattern();

        private const int PosterWidth = 300;

        private readonly IHttpClientFactory _httpClientFactory;
        private readonly IAPIInstanceManager _apiInstanceManager;

        public WebhookSender(IHttpClientFactory httpClientFactory, IAPIInstanceManager apiInstanceManager)
        {
            _httpClientFactory = httpClientFactory;
            _apiInstanceManager = apiInstanceManager;
        }

        // ntfy turns messages over 4096 bytes into attachments; a char is at most 3 bytes
        private const int NtfyMaxLength = 1300;

        private record Poster(byte[] Content, string ContentType, string FileName);

        /// <summary>
        /// The item's Primary image from its media server, attached to the message so Discord can show it even when the
        /// server isn't reachable from the internet. Null when there's none; the message then goes without it.
        /// </summary>
        private async Task<Poster?> FetchPosterAsync(string? serverId, string imageId, CancellationToken cancellationToken)
        {
            var api = serverId == null ? null : _apiInstanceManager.GetInstance(serverId);
            if (api == null) return null;
            try
            {
                using var response = await api.GetItemImage(imageId, PosterWidth, 90);
                string? contentType = response.Content.Headers.ContentType?.MediaType;
                if (!response.IsSuccessStatusCode || contentType is not ("image/jpeg" or "image/png" or "image/webp")) return null;
                byte[] content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                return new Poster(content, contentType, "poster." + contentType["image/".Length..].Replace("jpeg", "jpg"));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                return null;
            }
        }

        public static bool IsValidUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";

        public static Dictionary<string, string> ParseHeaders(string? json) =>
            string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? [];

        /// <summary>The standard payload every generic webhook gets, and what template tokens resolve against.</summary>
        public static object Envelope(WebhookEvent evt) => new
        {
            @event = evt.Event,
            timestamp = evt.Timestamp,
            server = evt.ServerId == null ? null : new { id = evt.ServerId, name = evt.ServerName },
            data = evt.Data
        };

        /// <summary>
        /// Replaces {{path}} tokens (e.g. {{data.user.name}}, {{data.items.0.name}}) with values from the envelope.
        /// Text is JSON-escaped without quotes, so text tokens belong inside a JSON string; numbers, objects and arrays are
        /// inserted as raw JSON; unknown and null tokens become empty.
        /// </summary>
        public static string ApplyTemplate(string template, WebhookEvent evt)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(Envelope(evt), JsonOptions));
            var root = doc.RootElement;
            return TokenPattern().Replace(template, match =>
            {
                JsonElement current = root;
                foreach (string segment in match.Groups[1].Value.Split('.'))
                {
                    if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(segment, out var child)) current = child;
                    else if (current.ValueKind == JsonValueKind.Array && int.TryParse(segment, out int index) && index >= 0 && index < current.GetArrayLength()) current = current[index];
                    else return "";
                }
                return current.ValueKind switch
                {
                    JsonValueKind.String => JsonEncodedText.Encode(current.GetString() ?? "", JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString(),
                    JsonValueKind.Null => "",
                    _ => current.GetRawText()
                };
            });
        }

        public async Task<WebhookDeliveryResult> SendAsync(Data.Schema.Webhooks webhook, WebhookEvent evt, CancellationToken cancellationToken = default)
        {
            long started = Stopwatch.GetTimestamp();
            long Elapsed() => (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            try
            {
                if (WebhookTargets.UrlError(webhook.Type, webhook.Url) is string urlError) return new(false, null, urlError, Elapsed());

                bool templated = !string.IsNullOrWhiteSpace(webhook.PayloadTemplate);
                Poster? poster = !templated && webhook.Type == WebhookTypes.Discord && evt.Data is WebhookPlaybackData playback
                    ? await FetchPosterAsync(evt.ServerId, playback.Item.ImageId, cancellationToken)
                    : null;
                string body = templated
                    ? ApplyTemplate(webhook.PayloadTemplate!, evt)
                    : webhook.Type switch
                    {
                        WebhookTypes.Discord => JsonSerializer.Serialize(DiscordMessage(evt, poster == null ? null : "attachment://" + poster.FileName), DiscordJsonOptions),
                        // No priority, so the service's own default applies
                        WebhookTypes.Gotify => JsonSerializer.Serialize(new { title = NotificationText(evt).Title, message = NotificationText(evt).Message }, JsonOptions),
                        WebhookTypes.Ntfy => JsonSerializer.Serialize(new { title = Clip(NotificationText(evt).Title, 250), message = Clip(NotificationText(evt).Message, NtfyMaxLength) }, JsonOptions),
                        _ => JsonSerializer.Serialize(Envelope(evt), JsonOptions)
                    };
                if (webhook.Type == WebhookTypes.Ntfy) body = NtfyBody(body, webhook.Url);
                byte[] bytes = Encoding.UTF8.GetBytes(body);

                using var request = new HttpRequestMessage(HttpMethod.Post, WebhookTargets.MessageUrl(webhook.Type, webhook.Url));
                var json = new ByteArrayContent(bytes);
                json.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
                if (poster != null)
                {
                    // Discord: the message as payload_json, the poster as an attachment the embed points at
                    var image = new ByteArrayContent(poster.Content);
                    image.Headers.ContentType = new MediaTypeHeaderValue(poster.ContentType);
                    request.Content = new MultipartFormDataContent { { json, "payload_json" }, { image, "files[0]", poster.FileName } };
                }
                else
                {
                    request.Content = json;
                }
                foreach (var (name, value) in ParseHeaders(webhook.Headers))
                {
                    if (!request.Headers.TryAddWithoutValidation(name, value)) request.Content.Headers.TryAddWithoutValidation(name, value);
                }
                request.Headers.UserAgent.ParseAdd(Global.UserAgent);
                request.Headers.Add(EventHeader, evt.Event);
                if (!string.IsNullOrEmpty(webhook.Secret) && webhook.Type != WebhookTypes.Discord
                    && !WebhookTargets.AddToken(request, webhook.Type, webhook.Secret))
                {
                    using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(webhook.Secret));
                    request.Headers.Add(SignatureHeader, "sha256=" + Convert.ToHexStringLower(hmac.ComputeHash(bytes)));
                }

                var client = _httpClientFactory.CreateClient(HttpClientName);
                using var response = await client.SendAsync(request, cancellationToken);
                if (response.IsSuccessStatusCode) return new(true, (int)response.StatusCode, null, Elapsed());

                string text = await response.Content.ReadAsStringAsync(cancellationToken);
                if (text.Length > 300) text = text[..300];
                return new(false, (int)response.StatusCode, $"Webhook returned {(int)response.StatusCode} {response.ReasonPhrase}: {text}".TrimEnd(' ', ':'), Elapsed());
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // A timeout surfaces as TaskCanceledException without our token being cancelled
                return new(false, null, ex is TaskCanceledException ? "The webhook timed out" : ex.Message, Elapsed());
            }
        }

        private static object DiscordMessage(WebhookEvent evt, string? thumbnailUrl = null)
        {
            string footer = evt.ServerName ?? "Jellystat";
            object Embed(string title, string? description, int color, object[]? fields = null) => new
            {
                embeds = new[]
                {
                    new
                    {
                        title = Clip(title, 256),
                        description = description == null ? null : Clip(description, 4096),
                        color,
                        fields,
                        thumbnail = thumbnailUrl == null ? null : new { url = thumbnailUrl },
                        footer = new { text = footer },
                        timestamp = evt.Timestamp
                    }
                }
            };

            switch (evt.Data)
            {
                case WebhookPlaybackData p:
                    string title = PlaybackTitle(p.Item);
                    bool ended = evt.Event == WebhookEvents.PlaybackEnded;
                    bool belowThreshold = evt.Event == WebhookEvents.PlaybackBelowThreshold;
                    var fields = new List<object>
                    {
                        new { name = "User", value = p.User.Name, inline = true },
                        new { name = "Client", value = $"{p.Client} ({p.Device})", inline = true },
                        new { name = "Play method", value = p.PlayMethod ?? "Unknown", inline = true }
                    };
                    if (p.WatchedSeconds is long watched) fields.Add(new { name = "Watched", value = FormatDuration(watched), inline = true });
                    if (belowThreshold) return Embed($"Not recorded (below minimum watch time): {title}", null, 0xE67E22, [.. fields]);
                    return Embed($"{(ended ? "Stopped" : "Playing")}: {title}", null, ended ? 0x95A5A6 : 0x00A4DC, [.. fields]);

                case WebhookMediaAddedData m:
                    var rows = m.Items.Take(15).ToList();
                    string table = MediaTable(rows);
                    if (m.Count > rows.Count) table += $"\n...and {m.Count - rows.Count} more";
                    return Embed($"{m.Count} new item{(m.Count == 1 ? "" : "s")} added", table, 0x2ECC71);

                case WebhookSyncCompletedData s:
                    var libraryLines = s.Libraries.Take(20).Select(l => $"- {l.Name}").ToList();
                    if (s.Libraries.Count > libraryLines.Count) libraryLines.Add($"...and {s.Libraries.Count - libraryLines.Count} more");
                    return Embed($"Full sync completed ({s.Libraries.Count} librar{(s.Libraries.Count == 1 ? "y" : "ies")})",
                        libraryLines.Count > 0 ? string.Join("\n", libraryLines) : null, 0x9B59B6,
                        [
                            new { name = "Added", value = s.Added.ToString(), inline = true },
                            new { name = "Updated", value = s.Updated.ToString(), inline = true },
                            new { name = "Archived", value = s.Archived.ToString(), inline = true },
                            new { name = "Took", value = FormatDuration(s.DurationSeconds), inline = true }
                        ]);

                case WebhookTestData t:
                    return Embed("Jellystat webhook test", t.Message, 0x3498DB);

                default:
                    return new { content = evt.Event };
            }
        }

        private static string PlaybackTitle(WebhookPlaybackItem item) => item.SeriesName != null
            ? $"{item.SeriesName}{(item.SeasonNumber != null && item.EpisodeNumber != null ? $" S{item.SeasonNumber:00}E{item.EpisodeNumber:00}" : "")} - {item.Name}"
            : item.Name;

        private static string NtfyBody(string body, string url)
        {
            var message = JsonNode.Parse(body)!.AsObject();
            message["topic"] ??= WebhookTargets.NtfyTopic(url);
            return message.ToJsonString(JsonOptions);
        }

        /// <summary>Plain text title and message for push services.</summary>
        private static (string Title, string Message) NotificationText(WebhookEvent evt)
        {
            string title;
            var lines = new List<string>();
            switch (evt.Data)
            {
                case WebhookPlaybackData p:
                    string prefix = evt.Event switch
                    {
                        WebhookEvents.PlaybackEnded => "Stopped",
                        WebhookEvents.PlaybackBelowThreshold => "Not recorded (below minimum watch time)",
                        _ => "Playing"
                    };
                    title = $"{prefix}: {PlaybackTitle(p.Item)}";
                    lines.Add($"User: {p.User.Name}");
                    lines.Add($"Client: {p.Client} ({p.Device})");
                    lines.Add($"Play method: {p.PlayMethod ?? "Unknown"}");
                    if (p.WatchedSeconds is long watched) lines.Add($"Watched: {FormatDuration(watched)}");
                    break;

                case WebhookMediaAddedData m:
                    title = $"{m.Count} new item{(m.Count == 1 ? "" : "s")} added";
                    lines.AddRange(m.Items.Take(15).Select(i => $"- {i.Title}{(i.LibraryName == null ? "" : $" ({i.LibraryName})")}"));
                    if (m.Count > lines.Count) lines.Add($"...and {m.Count - lines.Count} more");
                    break;

                case WebhookSyncCompletedData s:
                    title = $"Full sync completed ({s.Libraries.Count} librar{(s.Libraries.Count == 1 ? "y" : "ies")})";
                    lines.AddRange(s.Libraries.Take(20).Select(l => $"- {l.Name}"));
                    if (s.Libraries.Count > lines.Count) lines.Add($"...and {s.Libraries.Count - lines.Count} more");
                    lines.Add($"Added: {s.Added}, updated: {s.Updated}, archived: {s.Archived}");
                    lines.Add($"Took: {FormatDuration(s.DurationSeconds)}");
                    break;

                case WebhookTestData t:
                    title = "Jellystat webhook test";
                    lines.Add(t.Message);
                    break;

                default:
                    title = "Jellystat";
                    lines.Add(evt.Event);
                    break;
            }
            if (evt.ServerName != null) lines.Add($"Server: {evt.ServerName}");
            return (title, string.Join("\n", lines));
        }

        /// <summary>Discord has no table markup, so this aligns columns in a code block, sized to stay on one line in an embed.</summary>
        private static string MediaTable(IReadOnlyList<WebhookMediaItem> items)
        {
            static string Cell(string? text, int width) => Clip((text ?? "").Replace('`', '\''), width).PadRight(width);
            int Width(string header, IEnumerable<string?> values, int max) =>
                Math.Min(max, values.Select(v => v?.Length ?? 0).Append(header.Length).Max());

            int library = Width("Library", items.Select(i => i.LibraryName), 14);
            int name = Width("Name", items.Select(i => i.Title), 34);
            int type = Width("Type", items.Select(i => i.Type), 7);

            var lines = new List<string> { $"{Cell("Library", library)}  {Cell("Name", name)}  {Cell("Type", type)}".TrimEnd() };
            foreach (var item in items)
            {
                string[] title = WrapTwoLines(item.Title.Replace('`', '\''), name);
                lines.Add($"{Cell(item.LibraryName, library)}  {Cell(title[0], name)}  {Cell(item.Type, type)}".TrimEnd());
                if (title.Length > 1) lines.Add($"{new string(' ', library)}  {title[1]}");
            }
            return "```\n" + string.Join("\n", lines) + "\n```";
        }

        /// <summary>Breaks at the last space that fits (mid-word if there's none); only text past the second line is clipped.</summary>
        private static string[] WrapTwoLines(string text, int width)
        {
            if (text.Length <= width) return [text];
            int cut = text.LastIndexOf(' ', width);
            if (cut <= 0) cut = width;
            return [text[..cut].TrimEnd(), Clip(text[cut..].TrimStart(), width)];
        }

        private static string Clip(string text, int max) => text.Length > max ? text[..(max - 1)] + "…" : text;

        private static string FormatDuration(long seconds)
        {
            var span = TimeSpan.FromSeconds(seconds);
            return span.TotalHours >= 1 ? $"{(int)span.TotalHours}h {span.Minutes}m" : $"{span.Minutes}m {span.Seconds}s";
        }
    }
}
