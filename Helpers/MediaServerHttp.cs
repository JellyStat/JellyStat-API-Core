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
    }
}
