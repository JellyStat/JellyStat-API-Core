using System.Net.Http.Headers;

namespace Jellystat_API_Core.Services.Webhooks
{
    /// <summary>Where each webhook type posts to and how its token is sent; shared by event webhooks and report deliveries.</summary>
    public static class WebhookTargets
    {
        public const string GotifyTokenHeader = "X-Gotify-Key";

        /// <summary>What's wrong with a webhook's URL, or null.</summary>
        public static string? UrlError(string type, string? url)
        {
            if (!WebhookSender.IsValidUrl(url)) return "The webhook URL must be an absolute http(s) URL";
            if (type == WebhookTypes.Ntfy && NtfyTopic(url!).Length == 0) return "The ntfy URL must include the topic, e.g. https://ntfy.sh/my-topic";
            return null;
        }

        /// <summary>Where JSON messages are posted.</summary>
        public static Uri MessageUrl(string type, string url) => type switch
        {
            WebhookTypes.Gotify => GotifyUrl(url),
            WebhookTypes.Ntfy => NtfyUrl(url),
            _ => new Uri(url)
        };

        /// <summary>Adds the secret as the service's token. False when the type's secret isn't a token.</summary>
        public static bool AddToken(HttpRequestMessage request, string type, string secret)
        {
            switch (type)
            {
                case WebhookTypes.Gotify:
                    request.Headers.Remove(GotifyTokenHeader);
                    request.Headers.Add(GotifyTokenHeader, secret.Trim());
                    return true;
                case WebhookTypes.Ntfy:
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret.Trim());
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>The topic a ntfy URL ends with, empty if there's none.</summary>
        public static string NtfyTopic(string url) => Uri.UnescapeDataString(new Uri(url).Segments[^1].Trim('/'));

        /// <summary>Messages go to /message on the Gotify server; accepts the server's URL with or without it.</summary>
        private static Uri GotifyUrl(string url)
        {
            var builder = new UriBuilder(url);
            string path = builder.Path.TrimEnd('/');
            builder.Path = path.EndsWith("/message") ? path : path + "/message";
            return builder.Uri;
        }

        /// <summary>ntfy takes JSON messages at the server's root, with the topic in the body.</summary>
        private static Uri NtfyUrl(string url)
        {
            var builder = new UriBuilder(url);
            string path = builder.Path.TrimEnd('/');
            builder.Path = path[..(path.LastIndexOf('/') + 1)];
            return builder.Uri;
        }
    }
}
