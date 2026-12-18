using EFCore.BulkExtensions;
using Jellystat_API_Core.Attributes;
using Jellystat_API_Core.Classes.API.@interface;
using Jellystat_API_Core.Data;
using Jellystat_API_Core.Data.Schema;
using Jellystat_API_Core.Enums;
using Jellystat_API_Core.Extensions;
using Jellystat_API_Core.Helpers;
using Jellystat_API_Core.Models.API.Base;
using Jellystat_API_Core.Services.TaskLogging;
using Jellystat_API_Core.Services.Webhooks;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace Jellystat_API_Core.Classes.Tasks
{
    public class SyncTask : BaseTask
    {

        public iAPI api { get; set; }
        private readonly IServiceScopeFactory _serviceScopeFactory;

        public SyncTask(iAPI api, IServiceScopeFactory serviceScopeFactory)
        {
            this.api = api;
            _serviceScopeFactory = serviceScopeFactory;
        }

        public async Task FullSync(CancellationToken cancellationToken)
        {
            if (IsRunning)
            {
                Debug.WriteLine($"Sync already running for server {api.config.Name}, skipping.");
                return;
            }

            IsRunning = true;

            try
            {
                using (var scope = _serviceScopeFactory.CreateScope())
                {
                    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    var loggingService = scope.ServiceProvider.GetRequiredService<ITaskLogging>();
                    Logs log = await loggingService.CreateLogAsync(TaskTypes.FullSync, api.config.Id);

                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        DateTime started = DateTime.UtcNow;
                        await loggingService.AddMessageAsync(log, $"Starting full sync for server {api.config.Name}");
                        IList<BaseUser> users = await SyncUsers(context, log, loggingService, cancellationToken);
                        List<Libraries> libraries = await SyncLibraries(context, log, loggingService, cancellationToken);
                        await SyncUserLibraries(context, users, log, loggingService, cancellationToken);
                        List<ExcludedLibraries> excludedLibraries = await context.ExcludedLibraries.Where(l => l.ServerId == api.config.Id).ToListAsync(cancellationToken);
                        List<Libraries> syncedLibraries = libraries.Where(l => !excludedLibraries.Any(el => el.LibraryId == l.Id)).ToList();
                        List<string> failedLibraryIds = await SyncLibraryItems(context, syncedLibraries, log, loggingService, cancellationToken);
                        StagingCounts counts = await UpdateFromStaging(context, log, loggingService, true, cancellationToken, failedLibraryIds);
                        await RecordLibrarySizes(context, syncedLibraries.Where(l => !failedLibraryIds.Contains(l.Id)).ToList(), log, loggingService, cancellationToken);
                        await MigrateArchivedActivity(context, log, loggingService);
                        await loggingService.AddMessageAsync(log, $"Full sync completed for server {api.config.Name}");
                        await loggingService.SuccessAsync(log);

                        scope.ServiceProvider.GetRequiredService<IWebhookPublisher>().Publish(new WebhookEvent(WebhookEvents.SyncCompleted, api.config.Id, api.config.Name,
                            new WebhookSyncCompletedData("full", syncedLibraries.Select(l => new WebhookSyncLibrary(l.Id, l.Name, l.Type.ToString())).ToList(),
                                counts.Added, counts.Updated, counts.Archived, (long)(DateTime.UtcNow - started).TotalSeconds)));

                        context.ChangeTracker.Clear();
                    }
                    catch (OperationCanceledException)
                    {
                        await loggingService.AddMessageAsync(log, $"Full sync cancelled for server {api.config.Name}");
                        await loggingService.ErrorAsync(log);
                        Debug.WriteLine($"Full sync cancelled for server {api.config.Name}");
                    }
                    catch (Exception ex)
                    {
                        await loggingService.AddMessageAsync(log, $"Error running Full Sync: {ex.Message}");
                        await loggingService.ErrorAsync(log);
                        Debug.WriteLine($"Error running Full Sync: {ex.Message}");
                    }
                    finally
                    {
                        // Also after a failure: the steps before it may already have committed
                        await scope.ServiceProvider.GetRequiredService<IOutputCacheStore>().EvictByTagAsync(UserScopedCachePolicy.Tag, CancellationToken.None);
                    }
                }
            }
            finally
            {
                IsRunning = false;
            }
        }

        public async Task PartialSync(CancellationToken cancellationToken)
        {
            if (IsRunning)
            {
                Debug.WriteLine($"Partial sync already running for server {api.config.Name}, skipping.");
                return;
            }

            IsRunning = true;

            try
            {
                using (var scope = _serviceScopeFactory.CreateScope())
                {
                    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                    var loggingService = scope.ServiceProvider.GetRequiredService<ITaskLogging>();
                    Logs log = await loggingService.CreateLogAsync(TaskTypes.PartialSync, api.config.Id);

                    try
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        await loggingService.AddMessageAsync(log, $"Starting partial sync for server {api.config.Name}");
                        IList<BaseUser> users = await SyncUsers(context, log, loggingService, cancellationToken);
                        List<Libraries> libraries = await SyncLibraries(context, log, loggingService, cancellationToken);
                        await SyncUserLibraries(context, users, log, loggingService, cancellationToken);
                        await SyncLibraryItems(context, libraries, log, loggingService, cancellationToken, 1);
                        await UpdateFromStaging(context, log, loggingService, false, cancellationToken);
                        await MigrateArchivedActivity(context, log, loggingService);
                        await loggingService.AddMessageAsync(log, $"Partial sync completed for server {api.config.Name}");
                        await loggingService.SuccessAsync(log);

                        context.ChangeTracker.Clear();
                    }
                    catch (OperationCanceledException)
                    {
                        await loggingService.AddMessageAsync(log, $"Partial sync cancelled for server {api.config.Name}");
                        await loggingService.ErrorAsync(log);
                        Debug.WriteLine($"Partial sync cancelled for server {api.config.Name}");
                    }
                    catch (Exception ex)
                    {
                        await loggingService.AddMessageAsync(log, $"Error running Partial Sync: {ex.Message}");
                        await loggingService.ErrorAsync(log);
                        Debug.WriteLine($"Error running Partial Sync: {ex.Message}");
                    }
                    finally
                    {
                        // Also after a failure: the steps before it may already have committed
                        await scope.ServiceProvider.GetRequiredService<IOutputCacheStore>().EvictByTagAsync(UserScopedCachePolicy.Tag, CancellationToken.None);
                    }
                }
            }
            finally
            {
                IsRunning = false;
            }
        }

        private async Task<IList<BaseUser>> SyncUsers(ApplicationDbContext context, Logs log, ITaskLogging loggingService, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            IList<BaseUser> users = (await api.GetUsers()).ToList();
            await loggingService.AddMessageAsync(log, $"Fetching Users");
            List<Users> existingUsers = await context.Users.Where(u => u.ServerId == api.config.Id).ToListAsync(cancellationToken);

            List<Users> usersToRemove = existingUsers.Where(u => !users.Any(eu => eu.Id == u.Id)).ToList();
            List<BaseUser> usersToAdd = users.Where(u => !existingUsers.Any(eu => eu.Id == u.Id)).ToList();
            List<BaseUser> usersToUpdate = users.Where(u => existingUsers.Any(eu => eu.Id == u.Id)).ToList();

            foreach (BaseUser user in usersToUpdate)
            {
                Users existingUser = existingUsers.First(u => u.Id == user.Id);
                existingUser.Username = user.Name;
                existingUser.ImageTag = user.ImageTag;
            }

            if (usersToUpdate.Any())
            {
                await loggingService.AddMessageAsync(log, $"Updating {usersToUpdate.Count} users");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await context.BulkInsertAsync(usersToAdd.Select(u => new Users
            {
                Id = u.Id,
                ServerId = api.config.Id,
                Username = u.Name,
                ImageTag = u.ImageTag
            }));

            if (usersToAdd.Any())
            {
                await loggingService.AddMessageAsync(log, $"Added {usersToAdd.Count} users");
            }

            cancellationToken.ThrowIfCancellationRequested();
            await context.BulkDeleteAsync(usersToRemove);

            if (usersToRemove.Any())
            {
                await loggingService.AddMessageAsync(log, $"Removed {usersToRemove.Count} users");
            }

            await context.SaveChangesAsync(cancellationToken);

            await loggingService.AddMessageAsync(log, $"Synced users for server {api.config.Name}");

            return users;
        }

        private async Task<List<Libraries>> SyncLibraries(ApplicationDbContext context, Logs log, ITaskLogging loggingService, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await loggingService.AddMessageAsync(log, $"Fetching Libraries");
            List<BaseLibrary> libraries = (await api.GetLibraries()).ToList();
            List<LibraryTypes> excludedLibraryTypes = [LibraryTypes.BoxSets, LibraryTypes.Unknown, LibraryTypes.Books]; //books disabled until it can be worked on
            libraries = libraries.Where(l => !excludedLibraryTypes.Contains(l.Type)).ToList();

            await loggingService.AddMessageAsync(log, $"Fetched {libraries.Count} libraries");
            List<Libraries> existingLibraries = await context.Libraries.Where(l => l.ServerId == api.config.Id).ToListAsync(cancellationToken);

            List<Libraries> librariesToArchive = existingLibraries.Where(l => !l.archived && !libraries.Any(el => el.Id == l.Id)).ToList();
            List<BaseLibrary> librariesToAdd = libraries.Where(l => !existingLibraries.Any(el => el.Id == l.Id)).ToList();
            List<BaseLibrary> librariesToUpdate = libraries.Where(l => existingLibraries.Any(el => el.Id == l.Id)).ToList();

            foreach (BaseLibrary library in librariesToUpdate)
            {
                Libraries existingLibrary = existingLibraries.First(l => l.Id == library.Id);
                existingLibrary.Name = library.Name;
                existingLibrary.Type = library.Type;
                existingLibrary.ImageTag = library.ImageTag;
                existingLibrary.ImageHash = library.ImageHash;
                existingLibrary.archived = library.archived;
            }

            if (librariesToAdd.Any())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await context.BulkInsertAsync(librariesToAdd.Select(l => new Libraries
                {
                    Id = l.Id,
                    ServerId = api.config.Id,
                    Name = l.Name,
                    Type = l.Type,
                    ImageTag = l.ImageTag,
                    ImageHash = l.ImageHash,
                    archived = l.archived
                }));

                await loggingService.AddMessageAsync(log, $"Added {librariesToAdd.Count} libraries");
            }

            if (librariesToUpdate.Any())
            {
                cancellationToken.ThrowIfCancellationRequested();
                await context.BulkUpdateAsync(librariesToUpdate.Select(l => new Libraries
                {
                    Id = l.Id,
                    ServerId = api.config.Id,
                    Name = l.Name,
                    Type = l.Type,
                    ImageTag = l.ImageTag,
                    ImageHash = l.ImageHash,
                    archived = l.archived
                }));

                await loggingService.AddMessageAsync(log, $"Updating {librariesToUpdate.Count} libraries");
            }

            foreach (Libraries library in librariesToArchive)
            {
                library.archived = true;
            }

            if (librariesToArchive.Any())
            {
                await loggingService.AddMessageAsync(log, $"Archived {librariesToArchive.Count} libraries");
            }

            await context.SaveChangesAsync(cancellationToken);

            await loggingService.AddMessageAsync(log, $"Synced libraries for server {api.config.Name}");

            return libraries.Select(l => new Libraries
            {
                Id = l.Id,
                ServerId = api.config.Id,
                Name = l.Name,
                Type = l.Type,
                ImageTag = l.ImageTag,
                ImageHash = l.ImageHash,
                archived = l.archived
            }).ToList();

        }

        /// <summary>
        /// Stores which synced libraries each user may view, as set in Jellyfin/Emby. A user without a policy gets no libraries.
        /// </summary>
        private async Task SyncUserLibraries(ApplicationDbContext context, IList<BaseUser> users, Logs log, ITaskLogging loggingService, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            List<string> libraryIds = await context.Libraries.Where(l => l.ServerId == api.config.Id).Select(l => l.Id).ToListAsync(cancellationToken);
            List<UserLibraries> existing = await context.UserLibraries.AsNoTracking().Where(ul => ul.ServerId == api.config.Id).ToListAsync(cancellationToken);

            HashSet<(string UserId, string LibraryId)> existingKeys = existing.Select(ul => (ul.UserId, ul.LibraryId)).ToHashSet();
            HashSet<(string UserId, string LibraryId)> allowed = users
                .Where(u => u.Policy != null)
                .SelectMany(u => libraryIds.Where(u.Policy!.CanView).Select(id => (u.Id, id)))
                .ToHashSet();

            List<UserLibraries> toRemove = existing.Where(ul => !allowed.Contains((ul.UserId, ul.LibraryId))).ToList();
            List<UserLibraries> toAdd = allowed.Where(a => !existingKeys.Contains(a))
                .Select(a => new UserLibraries { UserId = a.UserId, ServerId = api.config.Id, LibraryId = a.LibraryId })
                .ToList();

            if (toRemove.Any())
            {
                await context.BulkDeleteAsync(toRemove, cancellationToken: cancellationToken);
            }

            if (toAdd.Any())
            {
                await context.BulkInsertAsync(toAdd, cancellationToken: cancellationToken);
            }

            await loggingService.AddMessageAsync(log, $"Synced user library access for server {api.config.Name}");
        }

        /// <returns>The libraries whose items couldn't be fetched; nothing of theirs is in staging</returns>
        private async Task<List<string>> SyncLibraryItems(ApplicationDbContext context, List<Libraries> libraries, Logs log, ITaskLogging loggingService, CancellationToken cancellationToken, int limit = 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            List<string> failedLibraryIds = new List<string>();

            await loggingService.AddMessageAsync(log, $"Starting library items sync for server {api.config.Name}");
            await context.ItemsStaging.ExecuteDeleteAsync(cancellationToken);
            foreach (Libraries library in libraries)
            {
                cancellationToken.ThrowIfCancellationRequested();

                int total = 0;
                IList<BaseItem> items = new List<BaseItem>();
                int index = 0;

                int limitCounter = limit;

                await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
                {

                    try
                    {
                        await loggingService.AddMessageAsync(log, $"Fetching items for library {library.Name} (id: {library.Id})");
                        while ((items = await api.GetItemsFromParentId(library.Id, null, index)).Count > 0 && (limit > 0 ? limitCounter-- > 0 : true))
                        {
                            cancellationToken.ThrowIfCancellationRequested();

                            total += items.Count;
                            await context.BulkInsertAsync(items.Select(i => new ItemsStaging
                            {
                                Id = i.Id,
                                ServerId = i.ServerId,
                                Name = StripNul(i.Name),
                                LibraryId = library.Id,
                                DateCreated = i.DateCreated,
                                MediaStreams = StripNul(i.MediaStreams),
                                Duration = i.RunTimeTicks ?? 0,
                                Type = i.Type,
                                ImageTag = StripNul(i.ImageTag),
                                ImageHash = StripNul(i.ImageHash),
                                Genres = i.Genres?.Select(g => StripNul(g)).ToList()!,
                                Path = StripNul(i.Path),
                                Size = i.Size,
                                Bitrate = i.Bitrate,
                                ParentId = i.ParentId,
                                ParentIndex = i.ParentIndex,
                                Index = i.Index,
                                Codec = StripNul(i.Codec),
                                Resolution = StripNul(i.Resolution),
                            }));

                            index += items.Count;
                            items = []; // frees memory before next fetch, which is important for large libraries
                            await Task.Delay(100, cancellationToken); // small delay to reduce load on server and database
                        }

                        await loggingService.AddMessageAsync(log, $"Finished library items sync for library {library.Name} (total: {total})");

                        // Commit if everything is successful
                        await transaction.CommitAsync(cancellationToken);

                    }
                    catch (OperationCanceledException)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        throw;
                    }
                    catch (Exception ex)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        failedLibraryIds.Add(library.Id);
                        await loggingService.AddMessageAsync(log, $"Error during library items sync for library {library.Name}: {ex.GetBaseException().Message}");
                        Debug.WriteLine($"Error during library items sync for library {library.Name}: {ex}");
                    }
                }
            }

            return failedLibraryIds;
        }
        // Postgres rejects NUL in text and jsonb, and media servers pass NULs through from broken file tags;
        // one such item would otherwise roll back its whole library
        [return: NotNullIfNotNull(nameof(value))]
        private static string? StripNul(string? value) => value?.Replace("\0", "");

        [return: NotNullIfNotNull(nameof(streams))]
        private static IList<BaseMediaStream>? StripNul(IList<BaseMediaStream>? streams)
        {
            // A null list from the API is passed through unchanged, as before
            foreach (BaseMediaStream stream in streams ?? [])
            {
                stream.Codec = StripNul(stream.Codec);
                stream.VideoRange = StripNul(stream.VideoRange);
                stream.DisplayTitle = StripNul(stream.DisplayTitle);
                stream.AspectRatio = StripNul(stream.AspectRatio);
            }
            return streams;
        }

        private static readonly HashSet<ItemTypes> MediaAddedTypes = [ItemTypes.Movie, ItemTypes.Series, ItemTypes.Episode, ItemTypes.Audio];

        /// <summary>Runs after the sync has committed, so a failure here only costs the notification, never the sync.</summary>
        private async Task PublishMediaAdded(ApplicationDbContext context, List<Items> newItems)
        {
            try
            {
                List<Items> media = newItems.Where(i => MediaAddedTypes.Contains(i.Type)).ToList();
                if (media.IsEmpty()) return;

                Dictionary<string, string> libraryNames = await context.Libraries.AsNoTracking()
                    .Where(l => l.ServerId == api.config.Id)
                    .ToDictionaryAsync(l => l.Id, l => l.Name);

                List<string> episodeIds = media.Where(i => i.Type == ItemTypes.Episode).Select(i => i.Id).ToList();
                var seriesNames = await (
                    from path in context.ItemsPath
                    join series in context.Items on path.AncestorId equals series.Id
                    where series.Type == ItemTypes.Series && episodeIds.Contains(path.DescendantId)
                    select new { path.DescendantId, series.Name })
                    .ToDictionaryAsync(x => x.DescendantId, x => x.Name);

                List<WebhookMediaItem> items = media
                    .Select(i => new WebhookMediaItem(i.Id, i.Name, i.Type.ToString(), i.LibraryId, libraryNames.GetValueOrDefault(i.LibraryId), i.ParentId, seriesNames.GetValueOrDefault(i.Id)))
                    .OrderBy(i => i.LibraryName)
                    .ThenBy(i => i.Title)
                    .ToList();

                using var scope = _serviceScopeFactory.CreateScope();
                scope.ServiceProvider.GetRequiredService<IWebhookPublisher>().Publish(new WebhookEvent(WebhookEvents.MediaAdded, api.config.Id, api.config.Name,
                    new WebhookMediaAddedData(items.Count, items.Count > WebhookMediaAddedData.MaxItems, items.Take(WebhookMediaAddedData.MaxItems).ToList())));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to publish the media.added webhook for server {api.config.Name}: {ex.Message}");
            }
        }

        private record StagingCounts(int Added, int Updated, int Archived);

        /// <summary>
        /// Sets each parent's Size to the sum of its children's sizes (0 when it has none).
        /// Aggregates in one grouped pass; a correlated subquery rescans ItemsStaging per parent and times out on large servers.
        /// </summary>
        private static Task RollUpStagingSizes(ApplicationDbContext context, ItemTypes parentType, ItemTypes childType, CancellationToken cancellationToken)
        {
            return context.Database.ExecuteSqlAsync($@"
                UPDATE ""ItemsStaging"" AS p
                SET ""Size"" = agg.total
                FROM (
                    SELECT parent.""Id"", COALESCE(SUM(child.""Size""), 0)::bigint AS total
                    FROM ""ItemsStaging"" AS parent
                    LEFT JOIN ""ItemsStaging"" AS child
                        ON child.""ParentId"" = parent.""Id"" AND child.""Type"" = {(int)childType}
                    WHERE parent.""Type"" = {(int)parentType}
                    GROUP BY parent.""Id""
                ) AS agg
                WHERE p.""Id"" = agg.""Id""", cancellationToken);
        }

        /// <summary>
        /// Saves today's (UTC) total size and item count for each synced library, replacing any earlier snapshot from today.
        /// Series and Seasons are skipped because their sizes are roll-ups of their children; archived items are gone from disk.
        /// Only called from a full sync: a partial sync reads too few items and archives nothing, so its totals would be wrong.
        /// </summary>
        private async Task RecordLibrarySizes(ApplicationDbContext context, List<Libraries> libraries, Logs log, ITaskLogging loggingService, CancellationToken cancellationToken)
        {
            string serverId = api.config.Id;
            string[] libraryIds = libraries.Where(l => !l.archived).Select(l => l.Id).ToArray();
            DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);

            int recorded = await context.Database.ExecuteSqlAsync($@"
                INSERT INTO ""LibrarySizeHistory"" (""ServerId"", ""LibraryId"", ""Date"", ""Size"", ""ItemCount"")
                SELECT l.""ServerId"", l.""Id"", {today}, COALESCE(SUM(i.""Size""), 0)::bigint, COUNT(i.""Id"")::int
                FROM ""Libraries"" AS l
                LEFT JOIN ""Items"" AS i
                    ON i.""ServerId"" = l.""ServerId"" AND i.""LibraryId"" = l.""Id""
                    AND NOT i.""archived""
                    AND i.""Type"" NOT IN ({(int)ItemTypes.Series}, {(int)ItemTypes.Season})
                WHERE l.""ServerId"" = {serverId} AND l.""Id"" = ANY({libraryIds})
                GROUP BY l.""ServerId"", l.""Id""
                ON CONFLICT (""ServerId"", ""LibraryId"", ""Date"")
                DO UPDATE SET ""Size"" = EXCLUDED.""Size"", ""ItemCount"" = EXCLUDED.""ItemCount""", cancellationToken);

            await loggingService.AddMessageAsync(log, $"Recorded size snapshot for {recorded} libraries on server {api.config.Name}");
        }

        private async Task<StagingCounts> UpdateFromStaging(ApplicationDbContext context, Logs log, ITaskLogging loggingService, bool performArchiveStep = true, CancellationToken cancellationToken = default, List<string>? failedLibraryIds = null)
        {
            cancellationToken.ThrowIfCancellationRequested();

            await loggingService.AddMessageAsync(log, $"Starting update from staging for server {api.config.Name}");
            await using (var transaction = await context.Database.BeginTransactionAsync(cancellationToken))
            {
                try
                {
                    var serverId = api.config.Id;

                    // Step 1: Update Seasons by summing their child Episodes
                    await RollUpStagingSizes(context, ItemTypes.Season, ItemTypes.Episode, cancellationToken);

                    // Step 2: Update Series by summing their child Seasons
                    // Since the previous command finished, the Season sizes are now accurate
                    await RollUpStagingSizes(context, ItemTypes.Series, ItemTypes.Season, cancellationToken);

                    // Update existing items from staging (pure EF, no materialization)
                    var updateQuery = from target in context.Items
                                      join source in context.ItemsStaging on target.Id equals source.Id
                                      where source.ServerId == serverId
                                      select new { target, source };

                    int updatedCount = await updateQuery.ExecuteUpdateAsync(s => s
                        .SetProperty(p => p.target.ServerId, p => p.source.ServerId)
                        .SetProperty(p => p.target.LibraryId, p => p.source.LibraryId)
                        .SetProperty(p => p.target.Name, p => p.source.Name)
                        .SetProperty(p => p.target.Type, p => p.source.Type)
                        .SetProperty(p => p.target.ImageTag, p => p.source.ImageTag)
                        .SetProperty(p => p.target.ImageHash, p => p.source.ImageHash)
                        .SetProperty(p => p.target.Genres, p => p.source.Genres)
                        .SetProperty(p => p.target.Duration, p => p.source.Duration)
                        .SetProperty(p => p.target.Path, p => p.source.Path)
                        .SetProperty(p => p.target.Size, p => p.source.Size)
                        .SetProperty(p => p.target.Bitrate, p => p.source.Bitrate)
                        .SetProperty(p => p.target.MediaStreams, p => p.source.MediaStreams)
                        .SetProperty(p => p.target.ParentId, p => p.source.ParentId)
                        .SetProperty(p => p.target.ParentIndex, p => p.source.ParentIndex)
                        .SetProperty(p => p.target.Index, p => p.source.Index)
                        .SetProperty(p => p.target.DateCreated, p => p.source.DateCreated)
                        .SetProperty(p => p.target.archived, false)
                        .SetProperty(p => p.target.Codec, p => p.source.Codec)
                        .SetProperty(p => p.target.Resolution, p => p.source.Resolution)
                        , cancellationToken);

                    await loggingService.AddMessageAsync(log, $"Updated {updatedCount} existing items from staging for server {api.config.Name}");

                    // Insert new items using AddRangeAsync with IQueryable
                    var newItemsQuery = context.ItemsStaging
                        .AsNoTracking()
                        .Where(s => s.ServerId == serverId && !context.Items.Any(i => i.Id == s.Id))
                        .Select(s => new Items
                        {
                            Id = s.Id,
                            ServerId = s.ServerId,
                            LibraryId = s.LibraryId,
                            Name = s.Name,
                            Type = s.Type,
                            ImageTag = s.ImageTag,
                            ImageHash = s.ImageHash,
                            Genres = s.Genres,
                            Duration = s.Duration,
                            Path = s.Path,
                            Size = s.Size,
                            Bitrate = s.Bitrate,
                            MediaStreams = s.MediaStreams,
                            ParentId = s.ParentId,
                            ParentIndex = s.ParentIndex,
                            Index = s.Index,
                            DateCreated = s.DateCreated,
                            archived = false,
                            Codec = s.Codec,
                            Resolution = s.Resolution,
                        });

                    // A server's first sync imports its whole library; that isn't news for the media.added webhook
                    bool hadItems = await context.Items.AnyAsync(i => i.ServerId == serverId, cancellationToken);
                    List<Items> newItems = await newItemsQuery.ToListAsync(cancellationToken);
                    await context.Items.AddRangeAsync(newItems, cancellationToken);
                    int insertedCount = await context.SaveChangesAsync(cancellationToken);
                    await loggingService.AddMessageAsync(log, $"Inserted {insertedCount} new items from staging for server {api.config.Name}");

                    int archivedCount = 0;
                    if (performArchiveStep)
                    {
                        // Archive items not in staging. A library whose fetch failed has nothing in staging, so its items
                        // are left alone; archiving them would also move their plays to same-name items elsewhere
                        List<string> skippedLibraryIds = failedLibraryIds ?? new List<string>();
                        archivedCount = await context.Items
                            .Where(i => i.ServerId == serverId &&
                                        !skippedLibraryIds.Contains(i.LibraryId) &&
                                        !context.ItemsStaging.Any(s => s.Id == i.Id && s.ServerId == serverId))
                            .ExecuteUpdateAsync(setters => setters.SetProperty(i => i.archived, true), cancellationToken);
                    }

                    await loggingService.AddMessageAsync(log, $"Archived {archivedCount} items not present in staging for server {api.config.Name}");

                    // Clean up staging
                    await context.ItemsStaging
                        .Where(s => s.ServerId == serverId)
                        .ExecuteDeleteAsync(cancellationToken);

                    // Rebuild the ItemsPath table using a recursive CTE, which is much faster than doing it in memory.
                    // The new paths go to a temporary table and only the differences are written back: a TRUNCATE would
                    // lock ItemsPath for every stats query until this transaction commits, and rewrite every row each sync
                    await context.Database.ExecuteSqlRawAsync(@"
                            CREATE TEMPORARY TABLE items_path_new ON COMMIT DROP AS
                            WITH RECURSIVE tree AS (
                                -- 1. Base Case: Select from Items directly
                                SELECT
                                    ""Id"" AS ancestor,
                                    ""Id"" AS descendant,
                                    0 AS depth
                                FROM ""Items""

                                UNION ALL

                                -- 2. Recursive Step: Reference the aliases defined above
                                SELECT
                                    t.ancestor,
                                    i.""Id"",
                                    t.depth + 1
                                FROM tree t
                                JOIN ""Items"" i ON i.""ParentId"" = t.descendant
                            )
                            SELECT ancestor, descendant, depth FROM tree", cancellationToken);
                    await context.Database.ExecuteSqlRawAsync(@"ANALYZE items_path_new", cancellationToken);

                    // Paths that are gone, or whose depth changed because an item moved
                    await context.Database.ExecuteSqlRawAsync(@"
                            DELETE FROM ""ItemsPath"" AS p
                            WHERE NOT EXISTS (
                                SELECT 1 FROM items_path_new AS n
                                WHERE n.ancestor = p.""AncestorId"" AND n.descendant = p.""DescendantId"" AND n.depth = p.""Depth"")", cancellationToken);
                    await context.Database.ExecuteSqlRawAsync(@"
                            INSERT INTO ""ItemsPath"" (""AncestorId"", ""DescendantId"", ""Depth"")
                            SELECT n.ancestor, n.descendant, n.depth
                            FROM items_path_new AS n
                            WHERE NOT EXISTS (
                                SELECT 1 FROM ""ItemsPath"" AS p
                                WHERE p.""AncestorId"" = n.ancestor AND p.""DescendantId"" = n.descendant)", cancellationToken);

                    // Update Activity table with Names from Items. Only rows whose name changed: rewriting every
                    // row on each sync bloats the table and holds the lock on ItemsPath for longer on big servers
                    int activityUpdatedCount = await context.Activity
                        .Where(a => a.ServerId == serverId
                            && (context.Items.Any(i => i.Id == a.ItemId && i.Name != a.Name)
                                || (a.SeriesId != null && context.Items.Any(i => i.Id == a.SeriesId && i.Name != a.SeriesName))))
                        .ExecuteUpdateAsync(setters => setters
                            .SetProperty(a => a.Name, a => context.Items
                                .Where(i => i.Id == a.ItemId && a.ServerId == serverId)
                                .Select(i => i.Name)
                                .FirstOrDefault() ?? a.Name)
                            .SetProperty(a => a.SeriesName, a => a.SeriesId != null
                                ? context.Items
                                    .Where(i => i.Id == a.SeriesId && a.ServerId == serverId)
                                    .Select(i => i.Name)
                                    .FirstOrDefault() ?? a.SeriesName
                                : a.SeriesName), cancellationToken);

                    await loggingService.AddMessageAsync(log, $"Updated {activityUpdatedCount} activity records with new item names for server {api.config.Name}");

                    int filledCount = await ActivityItemDetails.FillMissingAsync(context, cancellationToken);
                    if (filledCount > 0)
                    {
                        await loggingService.AddMessageAsync(log, $"Added missing runtime and item type to {filledCount} activity records");
                    }

                    await transaction.CommitAsync(cancellationToken);

                    if (hadItems) await PublishMediaAdded(context, newItems);
                    return new StagingCounts(insertedCount, updatedCount, archivedCount);
                }
                catch (OperationCanceledException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
                catch (Exception ex)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    Debug.WriteLine($"Error during updating items from staging for server '{api.config.Name}'. Transaction rolled back. Exception: {ex.Message}");
                    throw;
                }
            }
        }

        private async Task MigrateArchivedActivity(ApplicationDbContext context, Logs log, ITaskLogging loggingService)
        {
            try
            {
                var archivedActivityWithType = await context.Activity
                    .Where(a => a.ServerId == api.config.Id)
                    .Join(context.Items, a => a.ItemId, i => i.Id, (a, i) => new { Activity = a, Item = i })
                    .Where(joined => joined.Item.archived)
                    .Select(joined => new { joined.Activity, joined.Item.Type })
                    .ToListAsync();
                List<Data.Schema.Activity> archivedActivity = archivedActivityWithType.Select(a => a.Activity).ToList();

                if (archivedActivity.IsEmpty())
                {
                    Debug.WriteLine($"No archived activity found for server '{api.config.Name}'.");
                    await loggingService.AddMessageAsync(log, $"No archived activity found for server '{api.config.Name}'.");
                    return;
                }

                // Separate into movie and episode activity
                var movieNames = archivedActivity.Where(a => a.SeriesId == null).Select(a => a.Name).ToHashSet();
                var episodeData = archivedActivity.Where(a => a.SeriesId != null)
                    .GroupBy(a => new { a.SeriesName, a.Name })
                    .ToDictionary(g => g.Key, g => g.ToList());

                var seriesNames = episodeData.Keys.Select(k => k.SeriesName).ToHashSet();

                // Fetch all matching items in one optimized query.
                // Names aren't unique (the same film in two libraries, a book sharing a film's title), so match on
                // name and type, and take the first when several still match
                var movieItems = (await context.Items
                    .Where(i => i.ServerId == api.config.Id && !i.archived && movieNames.Contains(i.Name))
                    .ToListAsync())
                    .GroupBy(i => (i.Name, i.Type))
                    .ToDictionary(g => g.Key, g => g.First());

                // For episodes: get all series and their descendants in one query
                var episodeItems = await (
                    from series in context.Items
                    where series.ServerId == api.config.Id
                          && !series.archived
                          && seriesNames.Contains(series.Name)
                    join seriesPath in context.ItemsPath on series.Id equals seriesPath.AncestorId
                    join episodePath in context.ItemsPath on seriesPath.DescendantId equals episodePath.AncestorId
                    join episode in context.Items on episodePath.DescendantId equals episode.Id
                    where episode.ServerId == api.config.Id && !episode.archived && episode.ParentId != null
                    select new
                    {
                        SeriesName = series.Name,
                        SeriesId = series.Id,
                        EpisodeName = episode.Name,
                        EpisodeId = episode.Id,
                        SeasonId = episode.ParentId
                    })
                    .ToListAsync();

                // Create a lookup for fast matching
                var episodeLookup = episodeItems
                    .GroupBy(e => new { e.SeriesName, e.EpisodeName })
                    .ToDictionary(g => g.Key, g => g.First());

                int migratedCount = 0;

                // Migrate movie activity
                foreach (var (activity, type) in archivedActivityWithType.Where(a => a.Activity.SeriesId == null).Select(a => (a.Activity, a.Type)))
                {
                    if (movieItems.TryGetValue((activity.Name, type), out var item))
                    {
                        activity.ItemId = item.Id;
                        activity.SeriesName = null;
                        migratedCount++;
                    }
                }

                // Migrate episode activity
                foreach (var activity in archivedActivity.Where(a => a.SeriesId != null))
                {
                    var key = new { SeriesName = activity.SeriesName, EpisodeName = activity.Name };
                    if (episodeLookup.TryGetValue(key, out var item))
                    {
                        activity.ItemId = item.EpisodeId;
                        activity.SeriesId = item.SeriesId;
                        activity.SeasonId = item.SeasonId;
                        migratedCount++;
                    }
                }

                await context.SaveChangesAsync();

                await loggingService.AddMessageAsync(log, $"Migrated {migratedCount} archived activity records for server '{api.config.Name}'");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error during migrating archived activity for server '{api.config.Name}'. Exception: {ex.Message}");
                throw;
            }
        }




    }
}
