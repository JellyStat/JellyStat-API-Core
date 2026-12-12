namespace Jellystat_API_Core.Helpers
{
    /// <summary>
    /// HTTP handler for talking to the Jellyfin/Emby server. When REJECT_SELF_SIGNED_CERTIFICATES is false,
    /// certificate errors are ignored so servers behind self-signed certificates can be reached.
    /// </summary>
    public static class MediaServerHttp
    {
        public static HttpClientHandler CreateHandler()
        {
            var handler = new HttpClientHandler();
            if (!Global.RejectSelfSignedCertificates)
            {
                handler.ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
            }
            return handler;
        }

        /// <summary>
        /// Server URL as stored: scheme, host, port and base path (such as /jellyfin), without a trailing slash.
        /// A pasted web UI address (…/web/#/home.html or …/web/index.html) is cut back to the server root;
        /// a base path that only contains a web segment, such as /web/jellyfin, is kept.
        /// </summary>
        public static string ServerUrl(Uri uri)
        {
            string path = uri.AbsolutePath.TrimEnd('/');
            if (path.EndsWith("/web/index.html", StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^"/web/index.html".Length];
            }
            else if (path.EndsWith("/web", StringComparison.OrdinalIgnoreCase))
            {
                path = path[..^"/web".Length];
            }
            return (uri.GetLeftPart(UriPartial.Authority) + path).TrimEnd('/');
        }

        /// <summary>
        /// Base address for the server's HttpClient. The trailing slash keeps a base path such as /jellyfin
        /// when requests use relative paths ("System/Info").
        /// </summary>
        public static Uri BaseAddress(string url) => new Uri(url.TrimEnd('/') + "/");
    }
}
