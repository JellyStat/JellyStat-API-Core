using Jellystat_API_Core.Models.Reports;
using Jellystat_API_Core.Services.Reports.Rendering;
using Jellystat_API_Core.Services.Webhooks;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Jellystat_API_Core.Services.Reports.Delivery
{
    /// <summary>
    /// Every event webhook type, plus json. Generic sends multipart/form-data: "payload" (JSON metadata) + "file". Discord and
    /// ntfy get the message with the file as an attachment; Gotify can't take files, so it only gets the message.
    /// </summary>
    public static class ReportWebhookTypes
    {
        /// <summary>application/json: metadata plus the file as base64 (or the data itself for the json format).</summary>
        public const string Json = "json";

        public static readonly string[] All = [.. WebhookTypes.All, Json];
    }

    public class ReportWebhookTarget
    {
        public required string Url { get; set; }
        public string Type { get; set; } = WebhookTypes.Generic;
        public string? Secret { get; set; }
        public string? Message { get; set; }
    }

    public interface IReportWebhookSender
    {
        Task SendAsync(ReportWebhookTarget target, ReportRenderModel model, ReportFile file, CancellationToken cancellationToken = default);
    }

    public class ReportWebhookSender : IReportWebhookSender
    {
        public const string HttpClientName = "ReportWebhooks";
        public const string SignatureHeader = "X-Jellystat-Signature";

        private readonly IHttpClientFactory _httpClientFactory;

        public ReportWebhookSender(IHttpClientFactory httpClientFactory)
        {
            _httpClientFactory = httpClientFactory;
        }

        public static void ValidateUrl(string type, string? url)
        {
            if (WebhookTargets.UrlError(type, url) is string error) throw new ReportDefinitionException(error);
        }

        public async Task SendAsync(ReportWebhookTarget target, ReportRenderModel model, ReportFile file, CancellationToken cancellationToken = default)
        {
            ValidateUrl(target.Type, target.Url);
            if (!ReportWebhookTypes.All.Contains(target.Type)) throw new ReportDefinitionException($"Unknown webhook type '{target.Type}'");

            string message = ReportTokenResolver.Resolve(target.Message ?? "{{report.name}} ({{now|datetime}} UTC)", model, 1, model.Definition.Pages.Count);
            var metadata = new
            {
                @event = "report.generated",
                reportId = model.ReportId,
                reportName = model.Name,
                generatedAt = model.GeneratedAt,
                parameters = model.Parameters,
                message,
                fileName = file.FileName,
                contentType = file.ContentType,
                size = file.Content.Length
            };

            // ntfy files go to the topic itself, unlike its JSON messages
            using var request = new HttpRequestMessage(HttpMethod.Post, target.Type == WebhookTypes.Ntfy ? new Uri(target.Url) : WebhookTargets.MessageUrl(target.Type, target.Url));
            HttpContent content;
            switch (target.Type)
            {
                case WebhookTypes.Discord:
                    var discord = new MultipartFormDataContent();
                    // Discord rejects content over 2000 characters
                    discord.Add(new StringContent(JsonSerializer.Serialize(new { content = message.Length > 2000 ? message[..2000] : message }), Encoding.UTF8, "application/json"), "payload_json");
                    discord.Add(File(file), "files[0]", file.FileName);
                    content = discord;
                    break;

                case WebhookTypes.Gotify:
                    // Gotify rejects empty messages
                    content = new StringContent(JsonSerializer.Serialize(new { title = model.Name, message = string.IsNullOrWhiteSpace(message) ? file.FileName : message }, ReportJson.Options), Encoding.UTF8, "application/json");
                    break;

                case WebhookTypes.Ntfy:
                    // The file is the body, so the rest goes in headers
                    content = File(file);
                    request.Headers.Add("X-Title", HeaderValue(model.Name, 250));
                    request.Headers.Add("X-Message", HeaderValue(message, 1000));
                    request.Headers.Add("X-Filename", HeaderValue(file.FileName, 250));
                    break;

                case ReportWebhookTypes.Json:
                    object body = file.ContentType.StartsWith("application/json")
                        ? new { metadata, data = model.Data }
                        : new { metadata, data = Convert.ToBase64String(file.Content) };
                    content = new StringContent(JsonSerializer.Serialize(body, ReportJson.Options), Encoding.UTF8, "application/json");
                    break;

                default:
                    var multipart = new MultipartFormDataContent();
                    multipart.Add(new StringContent(JsonSerializer.Serialize(metadata, ReportJson.Options), Encoding.UTF8, "application/json"), "payload");
                    multipart.Add(File(file), "file", file.FileName);
                    content = multipart;
                    break;
            }

            if (!string.IsNullOrEmpty(target.Secret) && target.Type != WebhookTypes.Discord && !WebhookTargets.AddToken(request, target.Type, target.Secret))
            {
                // Sign the exact bytes that are sent, so the receiver can check them before parsing
                byte[] bytes = await content.ReadAsByteArrayAsync(cancellationToken);
                var signed = new ByteArrayContent(bytes);
                foreach (var header in content.Headers) signed.Headers.TryAddWithoutValidation(header.Key, header.Value);
                content.Dispose();
                content = signed;
                using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(target.Secret));
                request.Headers.Add(SignatureHeader, "sha256=" + Convert.ToHexStringLower(hmac.ComputeHash(bytes)));
            }
            request.Content = content;
            request.Headers.UserAgent.ParseAdd(Global.UserAgent);

            var client = _httpClientFactory.CreateClient(HttpClientName);
            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                string text = await response.Content.ReadAsStringAsync(cancellationToken);
                if (text.Length > 300) text = text[..300];
                throw new HttpRequestException($"Webhook returned {(int)response.StatusCode} {response.ReasonPhrase}: {text}");
            }
        }

        /// <summary>RFC 2047 encoded, so line breaks and non-ASCII text survive in a header.</summary>
        private static string HeaderValue(string text, int max) =>
            $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(text.Length > max ? text[..max] : text))}?=";

        private static ByteArrayContent File(ReportFile file)
        {
            var content = new ByteArrayContent(file.Content);
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(file.ContentType);
            return content;
        }
    }
}
