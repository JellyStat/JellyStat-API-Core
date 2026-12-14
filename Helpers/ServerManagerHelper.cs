using Jellystat_API_Core.Classes.API;
using Jellystat_API_Core.Classes.API.@interface;
using Jellystat_API_Core.Data;
using Jellystat_API_Core.Enums;
using Jellystat_API_Core.Models.API.Base;
using Jellystat_API_Core.Models.Jellystat;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Net;

namespace Jellystat_API_Core.Helpers
{
    public class ServerManagerHelper
    {
        private readonly ILogger? _logger;

        public ServerManagerHelper(ILogger? logger = null)
        {
            _logger = logger;
        }
        public async Task<Server?> UpdateConfig(Server server, ApplicationDbContext context)
        {
            try
            {

                if (await context.Servers.Where(s => s.Id == server.Id).FirstOrDefaultAsync() != null)
                {

                    await context.Servers.Where(s => s.Id == server.Id).ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.URL, server.URL)
                        .SetProperty(p => p.ExternalURL, server.ExternalURL)
                        .SetProperty(p => p.APIKey, server.APIKey)
                        .SetProperty(p => p.Name, server.Name)
                        .SetProperty(p => p.Type, server.Type)
                        .SetProperty(p => p.TaskSettings, server.TaskSettings)
                    );
                }
                else
                {
                    await context.Servers.AddAsync(new Data.Schema.Server { Id = server.Id, Name = server.Name, URL = server.URL, ExternalURL = server.ExternalURL, APIKey = server.APIKey, Type = server.Type, TaskSettings = server.TaskSettings });
                    await context.SaveChangesAsync();

                }
                await Global.APIInstanceManager.RegisterInstanceAsync(server);
                if (!Global.IsConfigured)
                {
                    await ConfigurationHelper.CheckIsConfiguredAsync(context);
                }
                return Global.APIInstanceManager.GetInstance(server.Id)?.config;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating server config: {ex.Message}");
                _logger?.LogError(ex, "Error updating server config for server {ServerId} ({Url})", server.Id, server.URL);
                return null;
            }
        }

        public async Task<(BaseSystemInfo? Info, string? Error)> GetSystemInfo(ServerTypes Type, string URL, string APIKey)
        {
            try
            {

                BaseSystemInfo? info = null;
                iAPI api;
                switch (Type)
                {
                    case ServerTypes.Jellyfin:
                        api = new JellyfinAPI(URL, APIKey);
                        info = await api.GetSystemInfo();
                        break;
                    case ServerTypes.Emby:
                        api = new EmbyAPI(URL, APIKey);
                        info = await api.GetSystemInfo();
                        break;

                }

                return (info, info == null ? ConnectionFailed : null);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error testing server connection: {ex.Message}");
                _logger?.LogError(ex, "Error testing server connection to {Url}", URL);
                return (null, DescribeConnectionError(ex));
            }
        }

        private const string ConnectionFailed = "Could not connect to server with the provided information";

        private static string DescribeConnectionError(Exception ex) => ex switch
        {
            HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } => "The server rejected the API key",
            HttpRequestException { StatusCode: HttpStatusCode status } => $"The server responded with HTTP {(int)status}, check the URL",
            HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "Secure connection failed, check the server certificate",
            HttpRequestException or TaskCanceledException => "Could not reach the server, check the URL",
            _ => ConnectionFailed
        };

        public async Task<bool> UpdateTasksInDatabase(string ServerId, TaskSettings[] taskSettings, ApplicationDbContext context)
        {
            try
            {
                await context.Servers.Where(s => s.Id == ServerId).ExecuteUpdateAsync(s => s
                      .SetProperty(p => p.TaskSettings, taskSettings.ToList())
                  );
                await context.SaveChangesAsync();
                return true;

            }
            catch (Exception ex)
            {
                return false;
            }
        }
    }
}
