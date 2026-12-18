using Jellystat_API_Core.Classes.API.@interface;
using Jellystat_API_Core.Classes.Tasks;
using Jellystat_API_Core.Enums;
using Jellystat_API_Core.Extensions;
using Jellystat_API_Core.Helpers;
using Jellystat_API_Core.Models.API.Base;
using Jellystat_API_Core.Models.API.Emby;
using Jellystat_API_Core.Models.Jellystat;
using Jellystat_API_Core.Models.WebSocket;
using Newtonsoft.Json;
using System.Diagnostics;

namespace Jellystat_API_Core.Classes.API
{
    public class EmbyAPI : iAPI
    {
        public Server config { get; set; }
        public string Version { get; set; }
        public string UserAgent { get; set; }

        public HttpClient httpClient { get; set; }

        public List<BaseSessionItem> SessionItems { get; set; }

        public ActivityMonitor activityMonitorTask { get; set; }

        public SyncTask syncTask { get; set; }

        public Action<WebSocketMessage>? OnMessageReceived { get; set; } = message =>
        {
            if (message == null || message.Message.IsEmpty())
            {
                return;
            }

            try
            {
                EventMessage<dynamic>? wsmessage = JsonConvert.DeserializeObject<EventMessage<dynamic>>(message.Message, Global.jsonSettings);

                if (wsmessage == null || wsmessage.Data == null)
                {
                    Debug.WriteLine($"[Websocket] Unavailable to deserialize message events or is null: {wsmessage}");
                    return;
                }

                if (wsmessage.MessageType == MessageTypes.Sessions)
                {
                    try
                    {

                        iAPI? instance = Global.APIInstanceManager.GetInstance(message.ClientId);
                        if (instance == null)
                        {
                            Debug.WriteLine($"[Websocket] No API instance found for client {message.ClientId}");
                            return;
                        }
                        List<SessionItem>? sessionItems = JsonConvert.DeserializeObject<List<SessionItem>>(wsmessage.Data!.ToString(), Global.jsonSettings);
                        List<SessionItem>? filteredSessionItems = sessionItems.Where(s => s.NowPlayingItem != null
                                                                                    && s.NowPlayingItem.Type != ItemTypes.Trailer
                                                                                    && !s.NowPlayingItem.Providers.Contains("prerolls.video")
                                                                                    && !instance.excludedUsers.Any(u => u.UserId == s.UserId)
                                                                                    ).ToList();

                        instance.SessionItems = filteredSessionItems.Cast<BaseSessionItem>().ToList();
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[Websocket] Error deserializing session data from client {message.ClientId}: {ex}");
                    }
                }
                else if (wsmessage.MessageType == MessageTypes.KeepAlive)
                {
                    //Debug.WriteLine($"[Websocket] KeepAlive message received from client {message.ClientId}");
                }
                else if (wsmessage.MessageType == MessageTypes.ForceKeepAlive)
                {
                    //Debug.WriteLine($"[Websocket] KeepAlive message received from client {message.ClientId}");
                }
                else
                {
                    Debug.WriteLine($"[Websocket] Unhandled Message Type Received: {message.Message}");
                }


            }
            catch (JsonReaderException jsonEx)
            {
                Debug.WriteLine($"[Websocket] Invalid JSON received from client {message.ClientId}: {jsonEx.Message}");
                Debug.WriteLine($"[Websocket] Message content: {message.Message}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[Websocket] Error processing message from client {message.ClientId}: {ex}");
            }
        };
        public Action<string>? OnConnected { get; set; } = clientId =>
        {
            Debug.WriteLine("[Websocket] Client connected: " + clientId);
            EventMessage<string> message = new EventMessage<string>(
                    Data: "0,1500",
                    MessageType: MessageTypes.SessionsStart
                );

            Debug.WriteLine($"Sending Message: {JsonConvert.SerializeObject(message)}");
            _ = Global.WebSocketClientService.SendMessageAsync(clientId, JsonConvert.SerializeObject(message));

        };
        // While the socket is down no session updates arrive, so the last list would keep every play running and its
        // duration growing until the connection is back. Dropping it ends those plays now; a play that is still going
        // when the connection returns is picked up again and merged into the same record.
        public Action<string>? OnDisconnected { get; set; } = clientId =>
        {
            Debug.WriteLine("[Websocket] Client disconnected: " + clientId);
            ClearSessions(clientId);
        };
        public Action<string, Exception>? OnError { get; set; } = (clientId, error) =>
        {
            Debug.WriteLine($"[Websocket] Error on client {clientId}: {error}");
            ClearSessions(clientId);
        };

        private static void ClearSessions(string clientId)
        {
            iAPI? instance = Global.APIInstanceManager.GetInstance(clientId);
            if (instance != null)
            {
                instance.SessionItems = new List<BaseSessionItem>();
            }
        }

        public List<Data.Schema.ExcludedUsers> excludedUsers { get; set; }
        public List<Data.Schema.ExcludedLibraries> excludedLibraries { get; set; }

        public EmbyAPI(Server config, List<Data.Schema.ExcludedUsers> excludedUsers, List<Data.Schema.ExcludedLibraries> excludedLibraries, IServiceScopeFactory serviceScopeFactory)
        {
            this.config = config;
            this.excludedUsers = excludedUsers;
            this.excludedLibraries = excludedLibraries;
            Version = "1.0.0";
            UserAgent = Global.UserAgent;
            httpClient = new HttpClient(MediaServerHttp.CreateHandler())
            {
                BaseAddress = MediaServerHttp.BaseAddress(config.URL),
                DefaultRequestHeaders =
                {
                    { "Authorization", String.Concat("MediaBrowser Token=","\"",this.config.APIKey,"\"") },
                    { "User-Agent", UserAgent }
                }
            };

            SessionItems = new List<BaseSessionItem>();


            if (!Global.WebSocketClientService.ClientExists(config.Id))
            {
                WebSocketClientConfig webSocketConfig = config.WebSocketConfig;
                webSocketConfig.OnMessageReceived = OnMessageReceived;
                webSocketConfig.OnConnected = OnConnected;
                webSocketConfig.OnDisconnected = OnDisconnected;
                webSocketConfig.OnError = OnError;
                Global.WebSocketClientService.AddClientAsync(webSocketConfig);
            }

            activityMonitorTask = new ActivityMonitor(this, serviceScopeFactory);
            activityMonitorTask.Start();

            syncTask = new SyncTask(this, serviceScopeFactory);

        }

        public EmbyAPI(string URL, string APIKey)
        {
            this.config = new Server { Id = "", Name = "", URL = URL, APIKey = APIKey };
            this.excludedUsers = new List<Data.Schema.ExcludedUsers>();
            this.excludedLibraries = new List<Data.Schema.ExcludedLibraries>();
            Version = "1.0.0";
            UserAgent = Global.UserAgent;
            httpClient = new HttpClient(MediaServerHttp.CreateHandler())
            {
                BaseAddress = MediaServerHttp.BaseAddress(config.URL),
                DefaultRequestHeaders =
                {
                    { "Authorization", String.Concat("MediaBrowser Token=","\"",this.config.APIKey,"\"") },
                    { "User-Agent", UserAgent }
                }
            };

            SessionItems = new List<BaseSessionItem>();
        }

        public async Task<IList<BaseUser>> GetUsers()
        {
            var response = await httpClient.GetAsync("Users");
            response.EnsureSuccessStatusCode();

            var responseWrapper = await response.Content.ReadAsJsonAsync<IList<User>>();
            List<User> users = responseWrapper.ToListOrDefault();
            await ConvertEnabledFoldersToIds(users);
            return users.Cast<BaseUser>().ToList();
        }

        /// <summary>
        /// Emby lists EnabledFolders by library Guid, while everything else uses the library Id.
        /// Folders that don't match a library are dropped.
        /// </summary>
        private async Task ConvertEnabledFoldersToIds(List<User> users)
        {
            Dictionary<string, string> idsByGuid = (await GetLibraries())
                .Cast<Library>()
                .Where(l => !string.IsNullOrEmpty(l.Guid))
                .ToDictionary(l => l.Guid!, l => l.Id, StringComparer.OrdinalIgnoreCase);

            foreach (User user in users.Where(u => u.Policy?.EnabledFolders != null))
            {
                user.Policy!.EnabledFolders = user.Policy.EnabledFolders!
                    .Where(idsByGuid.ContainsKey)
                    .Select(guid => idsByGuid[guid])
                    .ToList();
            }
        }

        public async Task<IList<BaseUser>> GetAdmins()
        {
            IList<BaseUser> users = await GetUsers();
            return users.Where(u => u.IsAdministrator).ToList();
        }

        public async Task<BaseUser?> GetUserById(string id)
        {
            IList<BaseUser> users = await GetUsers();
            BaseUser? user = users.FirstOrDefault(u => u.Id == id);
            return user;

        }

        private static readonly string[] CommonItemQueryParams =
        [
            "fields=MediaSources,DateCreated,Genres,Path",
            "isMissing=false",
            "GroupItemsIntoCollections=false",
            "excludeLocationTypes=Virtual",
            "ExcludeItemTypes=Folder,Studio,Genre,MusicArtist,Photo,PhotoAlbum,Book",
            "sortBy=DateCreated",
            "sortOrder=Descending"
        ];

        public async Task<IList<BaseItem>> GetItemsByIds(List<string> itemIds, int startIndex = 0, int increment = 200, int limit = 200, bool recursive = true)
        {
            if (itemIds.IsEmpty())
            {
                throw new ArgumentException("itemIds list cannot be empty.", nameof(itemIds));

            }
            var queryParams = new List<string>
            {
                $"Ids={string.Join(",", itemIds.Select(Uri.EscapeDataString))}",
                $"StartIndex={startIndex}",
                $"Limit={limit}",
                $"Recursive={recursive.ToString().ToLower()}"
            };
            queryParams.AddRange(CommonItemQueryParams);

            var queryString = string.Join("&", queryParams);
            var response = await httpClient.GetAsync($"Items?{queryString}");
            response.EnsureSuccessStatusCode();

            var responseWrapper = await response.Content.ReadAsJsonAsync<PaginatedResponse<Item>>();
            return responseWrapper.Items.Cast<BaseItem>().ToList();
        }


        public async Task<IList<BaseItem>> GetItemsFromParentId(string id, List<string>? itemIds = null, int startIndex = 0, int increment = 200, int limit = 200, bool recursive = true)
        {
            var queryParams = new List<string>
            {
                $"ParentId={Uri.EscapeDataString(id)}",
                $"StartIndex={startIndex}",
                $"Limit={limit}",
                $"Recursive={recursive.ToString().ToLower()}"
            };
            queryParams.AddRange(CommonItemQueryParams);

            if (itemIds != null && itemIds.Any())
            {
                queryParams.Add($"Ids={string.Join(",", itemIds.Select(Uri.EscapeDataString))}");
            }

            var queryString = string.Join("&", queryParams);
            var response = await httpClient.GetAsync($"Items?{queryString}");
            response.EnsureSuccessStatusCode();

            var responseWrapper = await response.Content.ReadAsJsonAsync<PaginatedResponse<Item>>();
            return responseWrapper.Items.Cast<BaseItem>().ToList();
        }


        public async Task<IList<BaseLibrary>> GetLibraries()
        {
            var response = await httpClient.GetAsync("Library/MediaFolders?isHidden=false");
            response.EnsureSuccessStatusCode();

            var responseWrapper = await response.Content.ReadAsJsonAsync<PaginatedResponse<Library>>();
            List<Library> libraries = responseWrapper.Items.ToListOrDefault();
            return libraries.Cast<BaseLibrary>().ToList();
        }

        public async Task<BaseSystemInfo> GetSystemInfo()
        {
            var response = await httpClient.GetAsync("System/Info");
            response.EnsureSuccessStatusCode();

            var systemInfo = await response.Content.ReadAsJsonAsync<SystemInfo>();
            return systemInfo;
        }

        public async Task<IList<BasePlugin>> GetInstalledPlugins()
        {
            var response = await httpClient.GetAsync("Plugins");
            response.EnsureSuccessStatusCode();

            var plugins = await response.Content.ReadAsJsonAsync<IList<Plugin>>();
            return plugins.Cast<BasePlugin>().ToList();
        }

        public async Task<List<Dictionary<string, string?>>?> SubmitPlaybackReportingQuery(string query, CancellationToken cancellationToken = default)
        {
            string body = JsonConvert.SerializeObject(new { CustomQueryString = query, ReplaceUserId = false });
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var response = await httpClient.PostAsync("user_usage_stats/submit_custom_query", content, cancellationToken);

            // The route only exists when the Playback Reporting plugin is installed on the Emby server
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();

            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            Newtonsoft.Json.Linq.JObject result = Newtonsoft.Json.Linq.JObject.Parse(json);

            if (result["results"] is not Newtonsoft.Json.Linq.JArray rows)
            {
                // The plugin reports SQL errors in "message" and leaves "results" empty
                string? message = result["message"]?.ToString();
                if (!string.IsNullOrWhiteSpace(message))
                {
                    throw new InvalidOperationException($"Playback Reporting query failed: {message}");
                }
                return new List<Dictionary<string, string?>>();
            }

            // The plugin spells the column list "colums"; accept "columns" too in case that's ever fixed
            List<string> columns = ((result["colums"] ?? result["columns"]) as Newtonsoft.Json.Linq.JArray)?
                .Select(c => c.ToString())
                .ToList() ?? new List<string>();

            return rows
                .OfType<Newtonsoft.Json.Linq.JArray>()
                .Select(row =>
                {
                    var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < row.Count && i < columns.Count; i++)
                    {
                        values[columns[i]] = row[i].Type == Newtonsoft.Json.Linq.JTokenType.Null ? null : row[i].ToString();
                    }
                    return values;
                })
                .ToList();
        }

        public IList<BaseSessionItem> GetSessionData()
        {
            return SessionItems;
        }

        public async Task Dispose()
        {
            await Global.WebSocketClientService.DisconnectClientAsync(config.Id);
            await Global.WebSocketClientService.RemoveClientAsync(config.Id);
            SessionItems.Clear();
            excludedUsers.Clear();
            excludedLibraries.Clear();
            await activityMonitorTask.StopAsync();
        }

        public async Task<bool> AuthenticateByUsername(string username, string password)
        {
            try
            {
                var authRequest = new
                {
                    Username = username,
                    Pw = password
                };

                var authHeader = $"MediaBrowser Client=\"{UserAgent}\", Device=\"JellystatAPI\", DeviceId=\"{Guid.NewGuid()}\", Version=\"{Version}\"";

                HttpClient _httpClient = new HttpClient(MediaServerHttp.CreateHandler())
                {
                    BaseAddress = MediaServerHttp.BaseAddress(config.URL),
                    DefaultRequestHeaders =
                {
                    { "Authorization", authHeader },
                    { "User-Agent", UserAgent }
                }
                };
                var content = new StringContent(JsonConvert.SerializeObject(authRequest), System.Text.Encoding.UTF8, "application/json");

                var response = await _httpClient.PostAsync("Users/AuthenticateByName", content);
                if (response.IsSuccessStatusCode)
                {
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error: {ex}");
                return false;
            }
        }
        public async Task<HttpResponseMessage> GetDeviceImage(string? icon, Uri? iconUrl = null)
        {
            if (iconUrl != null)
            {
                // Absolute URLs point at third-party hosts: never send them the server API key
                if (iconUrl.IsAbsoluteUri)
                {
                    return await ExternalImageFetcher.GetAsync(iconUrl);
                }

                // Server-relative paths go to the media server. "//host" would be resolved as a different host, so refuse it.
                string path = iconUrl.OriginalString;
                if (!path.StartsWith('/') || path.StartsWith("//"))
                {
                    return new HttpResponseMessage(System.Net.HttpStatusCode.BadRequest);
                }
                return await httpClient.GetAsync(iconUrl);
            }

            if (icon != null)
            {
                icon = Uri.EscapeDataString(icon.ToLowerInvariant());
            }

            //TODO: this needs to be changed
            return await httpClient.GetAsync($"web/assets/img/devices/{icon}");
        }

        public async Task<HttpResponseMessage> GetBackdropImage(string Id, int Width = 800, int Quality = 100, int Blur = 0)
        {
            return await httpClient.GetAsync($"Items/{Uri.EscapeDataString(Id)}/Images/Backdrop?fillWidth={Width}&quality={Quality}&blur={Blur}");
        }

        public async Task<HttpResponseMessage> GetItemImage(string Id, int Width = 800, int Quality = 100, int Blur = 0)
        {
            return await httpClient.GetAsync($"Items/{Uri.EscapeDataString(Id)}/Images/Primary?fillWidth={Width}&quality={Quality}&blur={Blur}");
        }

        public async Task<HttpResponseMessage> GetUserImage(string Id, int Width = 800, int Quality = 100, int Blur = 0)
        {
            return await httpClient.GetAsync($"Users/{Uri.EscapeDataString(Id)}/Images/Primary?fillWidth={Width}&quality={Quality}&blur={Blur}");
        }
    }
}
