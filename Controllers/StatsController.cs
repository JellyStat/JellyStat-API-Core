using Gridify;
using Jellystat_API_Core.Attributes;
using Jellystat_API_Core.Data;
using Jellystat_API_Core.Enums;
using Jellystat_API_Core.Extensions;
using Jellystat_API_Core.Models.Jellystat;
using Jellystat_API_Core.Services.API;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.EntityFrameworkCore;

namespace Jellystat_API_Core.Controllers
{
    [Authorize]
    [ApiController]
    [Route("[controller]")]
    [OutputCache(PolicyName = UserScopedCachePolicy.Name)]
    public class StatsController : Controller
    {
        private readonly IAPIInstanceManager _apiInstanceManager;
        private readonly ApplicationDbContext context;

        public StatsController(IAPIInstanceManager apiInstanceManager, ApplicationDbContext context)
        {

            _apiInstanceManager = apiInstanceManager;
            this.context = context;
        }

        [HttpGet("ItemStats", Name = "ItemStats")]
        [DefaultGridifyOrder(new[] { nameof(ItemsWithStats.PlayCount), nameof(ItemsWithStats.LatestActivityDate) }, new[] { true, true })]
        [DefaultGridifyPageSize(5)]
        public Paging<ItemsWithStats> GetItemStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }
            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);
            var _query = context.ItemsWithParentData.VisibleTo(HttpContext.User, context)
                         .Where(i => i.ServerId == ServerId)
                         .GroupJoin(context.ItemsPath,
                             item => item.Id,
                             path => path.AncestorId,
                             (item, paths) => new { item, paths })
                         .SelectMany(
                             x => x.paths,
                             (x, path) => new { x.item, path })
                         .GroupJoin(visibleActivity.Where(a => a.DateCreated >= cutoffDate),
                             x => x.path.DescendantId,
                             activity => activity.ItemId,
                             (x, activities) => new { x.item, activities })
                         .GroupBy(
                             x => x.item,
                             (item, group) => new ItemsWithStats
                             {
                                 Id = item.Id,
                                 ServerId = item.ServerId,
                                 LibraryId = item.LibraryId,
                                 ParentId = item.ParentId,
                                 Parent = item.Parent,
                                 Name = item.Name,
                                 DateCreated = item.DateCreated,
                                 MediaStreams = item.MediaStreams,
                                 Duration = item.Duration,
                                 Type = item.Type,
                                 ImageTag = item.ImageTag,
                                 ImageHash = item.ImageHash,
                                 Genres = item.Genres,
                                 Path = item.Path,
                                 Size = item.Size,
                                 Bitrate = item.Bitrate,
                                 ParentIndex = item.ParentIndex,
                                 Index = item.Index,
                                 archived = item.archived,
                                 Codec = item.Codec,
                                 Resolution = item.Resolution,

                                 Library = context.Libraries.FirstOrDefault(l => l.Id == item.LibraryId && l.ServerId == ServerId),
                                 PlayCount = group
                                     .SelectMany(g => g.activities)
                                     .Count(),

                                 PlayDuration = group
                                     .SelectMany(g => g.activities)
                                     .Sum(a => (long?)a.Duration) ?? 0,

                                 LatestActivityDate = group
                                     .SelectMany(g => g.activities)
                                     .Max(a => (DateTime?)a.DateCreated),

                                 LatestActivity = group
                                     .SelectMany(g => g.activities)
                                     .OrderByDescending(a => a.DateCreated)
                                     .FirstOrDefault()
                             });

            return _query.Gridify(query);
        }

        [HttpGet("MostPopularItems", Name = "MostPopularItems")]
        [DefaultGridifyOrder(new[] { nameof(ItemsWithStats.PlayCount), nameof(ItemsWithStats.LatestActivityDate) }, new[] { true, true })]
        [DefaultGridifyPageSize(5)]
        public Paging<ItemsWithStats> GetMostPopularItems([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }
            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);
            var _query = context.ItemsWithParentData.VisibleTo(HttpContext.User, context)
                        .Where(i => i.ServerId == ServerId)
                        .GroupJoin(context.ItemsPath,
                            item => item.Id,
                            path => path.AncestorId,
                            (item, paths) => new { item, paths })
                        .SelectMany(
                            x => x.paths,
                            (x, path) => new { x.item, path })
                        .GroupJoin(visibleActivity.Where(a => a.DateCreated >= cutoffDate),
                            x => x.path.DescendantId,
                            activity => activity.ItemId,
                            (x, activities) => new { x.item, activities })
                        .GroupBy(
                            x => x.item,
                            (item, group) => new ItemsWithStats
                            {
                                Id = item.Id,
                                ServerId = item.ServerId,
                                LibraryId = item.LibraryId,
                                ParentId = item.ParentId,
                                Parent = item.Parent,
                                Name = item.Name,
                                DateCreated = item.DateCreated,
                                MediaStreams = item.MediaStreams,
                                Duration = item.Duration,
                                Type = item.Type,
                                ImageTag = item.ImageTag,
                                ImageHash = item.ImageHash,
                                Genres = item.Genres,
                                Path = item.Path,
                                Size = item.Size,
                                Bitrate = item.Bitrate,
                                ParentIndex = item.ParentIndex,
                                Index = item.Index,
                                archived = item.archived,
                                Codec = item.Codec,
                                Resolution = item.Resolution,

                                Library = context.Libraries.FirstOrDefault(l => l.Id == item.LibraryId && l.ServerId == ServerId),

                                PlayCount = group
                                    .SelectMany(g => g.activities)
                                    .Select(a => a.UserId)
                                    .Distinct()
                                    .Count(),

                                PlayDuration = group
                                    .SelectMany(g => g.activities)
                                    .Sum(a => (long?)a.Duration) ?? 0,

                                LatestActivityDate = group
                                    .SelectMany(g => g.activities)
                                    .Max(a => (DateTime?)a.DateCreated),

                                LatestActivity = group
                                    .SelectMany(g => g.activities)
                                    .OrderByDescending(a => a.DateCreated)
                                    .FirstOrDefault()
                            });

            return _query.Gridify(query);
        }

        [HttpGet("LibraryStats", Name = "LibraryStats")]
        [DefaultGridifyOrder(new[] { nameof(LibrariesWithStats.PlayCount), nameof(LibrariesWithStats.LatestActivityDate) }, new[] { true, true })]
        [DefaultGridifyPageSize(5)]
        public Paging<LibrariesWithStats> GetLibraryStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }
            DateTime cutoffDate = days == 0
                ? DateTime.MinValue
                : DateTime.UtcNow.AddDays(-days);

            var _query = context.Libraries.VisibleTo(HttpContext.User, context)
                 .Where(i => i.ServerId == ServerId && !context.ExcludedLibraries.Select(el => el.LibraryId).Contains(i.Id))
                 .Select(library => new LibrariesWithStats
                 {
                     PlayCount = visibleActivity
                         .Where(activity => activity.DateCreated >= cutoffDate) // Simple comparison
                         .Join(context.Items,
                               activity => activity.ItemId,
                               item => item.Id,
                               (activity, item) => new { activity, item })
                         .Where(x => x.item.LibraryId == library.Id && x.item.ServerId == library.ServerId)
                         .Count(),

                     PlayDuration = (visibleActivity
                         .Where(activity => activity.DateCreated >= cutoffDate)
                         .Join(context.Items,
                               activity => activity.ItemId,
                               item => item.Id,
                               (activity, item) => new { activity, item })
                         .Where(x => x.item.LibraryId == library.Id && x.item.ServerId == library.ServerId)
                         .Select(x => (long?)x.activity.Duration)
                         .Sum() ?? 0),

                     PlaybackDuration = (context.Items
                         .Where(item => item.LibraryId == library.Id && item.ServerId == library.ServerId)
                         .Select(item => (long?)item.Duration)
                         .Sum() ?? 0),

                     Size = (context.Items
                         .Where(item => item.LibraryId == library.Id && item.ServerId == library.ServerId && (item.Type != ItemTypes.Series && item.Type != ItemTypes.Season))
                         .Select(item => (long?)item.Size)
                         .Sum() ?? 0),

                     TypeCounts = context.Items
                         .Where(item => item.LibraryId == library.Id && item.ServerId == library.ServerId)
                         .GroupBy(item => item.Type)
                         .Select(group => new TypeCountModel
                         {
                             Type = group.Key,
                             Count = group.Count()
                         })
                         .OrderBy(type => type.Type)
                         .ToList(),

                     LatestActivity = visibleActivity
                                      .Where(activity => context.Items
                                          .Where(item => item.LibraryId == library.Id && item.ServerId == library.ServerId)
                                          .Select(item => item.Id)
                                          .Contains(activity.ItemId))
                                      .OrderByDescending(a => a.DateCreated)
                                      .FirstOrDefault(),

                     LatestActivityDate = visibleActivity
                                      .Where(activity => context.Items
                                          .Where(item => item.LibraryId == library.Id && item.ServerId == library.ServerId)
                                          .Select(item => item.Id)
                                          .Contains(activity.ItemId))
                                      .Select(a => (DateTime?)a.DateCreated)
                                      .Max(),


                     // Library fields
                     Name = library.Name,
                     ServerId = library.ServerId,
                     Id = library.Id,
                     Type = library.Type,
                     ImageTag = library.ImageTag,
                     ImageHash = library.ImageHash,
                     archived = library.archived
                 });

            return _query.Gridify(query);
        }

        [HttpGet("MostUsedClients", Name = "MostUsedClients")]
        [DefaultGridifyOrder(new[] { nameof(ClientsWithStats.PlayCount), nameof(ClientsWithStats.LatestActivityDate) }, new[] { true, true })]
        [DefaultGridifyPageSize(5)]
        public Paging<ClientsWithStats> GetMostUsedClients([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }
            DateTime cutoffDate = days == 0
                                ? DateTime.MinValue
                                : DateTime.UtcNow.AddDays(-days);
            return visibleActivity
                .Where(activity => activity.DateCreated >= cutoffDate && activity.ServerId == ServerId)
                .GroupBy(activity => activity.Client)
                .Select(group => new ClientsWithStats
                {
                    ClientName = group.Key,
                    PlayCount = group.Count(),
                    PlayDuration = group.Sum(x => x.Duration),
                    LatestActivity = group.OrderByDescending(a => a.DateCreated).FirstOrDefault(),
                    LatestActivityDate = group.Select(a => (DateTime?)a.DateCreated).Max()
                })
                .Gridify(query);
        }

        [HttpGet("UserStats", Name = "UserStats")]
        [DefaultGridifyOrder(new[] { nameof(UsersWithStats.PlayCount), nameof(UsersWithStats.LatestActivityDate) }, new[] { true, true })]
        [DefaultGridifyPageSize(5)]
        public Paging<UsersWithStats> GetUserStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }
            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);
            return visibleActivity
                .Where(activity => activity.DateCreated >= cutoffDate && activity.ServerId == ServerId)
                .GroupBy(activity => activity.UserId)
                .Select(group => new UsersWithStats
                {
                    Id = group.Key,
                    Username = context.Users.Where(u => u.Id == group.Key).Select(u => u.Username).FirstOrDefault() ?? "Unknown",
                    ServerId = ServerId,
                    ImageTag = context.Users.Where(u => u.Id == group.Key).Select(u => u.ImageTag).FirstOrDefault(),
                    PlayCount = group.Count(),
                    PlayDuration = (group.Select(a => (long?)a.Duration).Sum() ?? 0),
                    LatestActivity = group.OrderByDescending(a => a.DateCreated).FirstOrDefault(),
                    LatestActivityDate = group.Select(a => (DateTime?)a.DateCreated).Max()

                })
                .Gridify(query);
        }

        [HttpGet("TranscodeStats", Name = "TranscodeStats")]
        [DefaultGridifyOrder(nameof(UsersWithStats.PlayCount), true)]
        [DefaultGridifyPageSize(5)]
        public Paging<TranscodesWithStats> GetTranscodeStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);
            return visibleActivity
                .Where(activity => activity.DateCreated >= cutoffDate && activity.ServerId == ServerId)
                .GroupBy(activity => activity.PlayMethod)
                .Select(group => new TranscodesWithStats
                {
                    Name = group.Key,
                    PlayCount = group.Count(),

                })
                .Gridify(query);
        }

        [HttpGet("TranscodeReasonStats", Name = "TranscodeReasonStats")]
        [DefaultGridifyOrder(nameof(TranscodesWithStats.PlayCount), true)]
        [DefaultGridifyPageSize(5)]
        public async Task<Paging<TranscodesWithStats>> GetTranscodeReasonStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30, CancellationToken cancellationToken = default)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);

            var transcodingInfos = await visibleActivity
                .Where(activity => activity.DateCreated >= cutoffDate && activity.ServerId == ServerId && activity.TranscodingInfo != null)
                .Select(activity => activity.TranscodingInfo)
                .ToListAsync(cancellationToken);

            // The reasons are an array inside a jsonb column, so they are counted here. A play can have several.
            return transcodingInfos
                .SelectMany(info => (info?.TranscodeReasons ?? []).Distinct())
                .GroupBy(reason => reason)
                .Select(group => new TranscodesWithStats { Name = group.Key, PlayCount = group.Count() })
                .AsQueryable()
                .Gridify(query);
        }

        [HttpGet("TranscodeDeviceStats", Name = "TranscodeDeviceStats")]
        [DefaultGridifyOrder(nameof(TranscodesWithStats.PlayCount), true)]
        [DefaultGridifyPageSize(5)]
        public async Task<Paging<TranscodesWithStats>> GetTranscodeDeviceStats([FromQuery] GridifyQuery query, string? ServerId, int days = 30, CancellationToken cancellationToken = default)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            DateTime cutoffDate = days == 0
                    ? DateTime.MinValue
                    : DateTime.UtcNow.AddDays(-days);

            // DirectPlay is false as soon as one stream was transcoded, the same rule the activity list uses
            var devices = await visibleActivity
                .Where(activity => activity.DateCreated >= cutoffDate && activity.ServerId == ServerId && !activity.DirectPlay)
                .GroupBy(activity => new { activity.Client, activity.Device })
                .Select(group => new
                {
                    group.Key.Client,
                    group.Key.Device,
                    PlayCount = group.Count()
                })
                .ToListAsync(cancellationToken);

            return devices
                .Select(device => new TranscodesWithStats
                {
                    Name = DeviceLabel(device.Client, device.Device),
                    PlayCount = device.PlayCount
                })
                .AsQueryable()
                .Gridify(query);
        }

        private static string DeviceLabel(string? client, string? device)
        {
            var label = string.Join(" - ", new[] { client, device }.Where(part => !string.IsNullOrWhiteSpace(part)));
            return label.Length > 0 ? label : "Unknown";
        }

        [HttpGet("StatTrends", Name = "StatTrends")]
        [DefaultGridifyPageSize(200)]
        public List<ChartStats> GetStatsByDay([FromQuery] GridifyQuery query, string? ServerId, StatMetric metric = StatMetric.Date)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            string dateFormat = "";
            if (metric == StatMetric.Date)
            {
                dateFormat = "yyyy-MM-dd";
            }
            if (metric == StatMetric.Hour)
            {
                dateFormat = "00':00";
            }

            // Join activity -> items -> libraries, prepare a base projection
            var baseQuery = visibleActivity
                .Where(activity => activity.ServerId == ServerId)
                .ApplyFiltering(query)
                .Join(context.Items,
                      activity => new { activity.ServerId, ItemId = activity.ItemId },
                      item => new { item.ServerId, ItemId = item.Id },
                      (activity, item) => new { activity, item })
                .Join(context.Libraries,
                      ai => new { ai.item.ServerId, ai.item.LibraryId },
                      lib => new { lib.ServerId, LibraryId = lib.Id },
                      (ai, lib) => new { ai.activity, ai.item, lib })
                .Select(x => new
                {
                    DateCreated = x.activity.DateCreated,
                    LibraryName = x.lib.Name,
                    Duration = (long?)x.activity.Duration ?? 0L
                });

            // Group by the caller's calendar: shift the stored UTC times by the offset the filter dates were sent with
            var (startDate, endDate, offset) = GetDateCreatedRange(query.Filter);
            if (offset != TimeSpan.Zero)
            {
                double offsetMinutes = offset.TotalMinutes;
                baseQuery = baseQuery.Select(x => new
                {
                    DateCreated = x.DateCreated.AddMinutes(offsetMinutes),
                    x.LibraryName,
                    x.Duration
                });
            }

            List<dynamic> grouped = null!;

            if (metric == StatMetric.Date)
            {
                grouped = baseQuery
                    .Select(x => new { Key = x.DateCreated.Date, x.LibraryName, x.Duration })
                    .GroupBy(x => x.Key)
                    .Select(g => new
                    {
                        Date = g.Key,
                        Libraries = g.GroupBy(x => x.LibraryName)
                                     .Select(lg => new
                                     {
                                         LibraryName = lg.Key,
                                         ActivityCount = lg.Count(),
                                         PlayDuration = lg.Sum(y => y.Duration)
                                     })
                                     .ToList()
                    })
                    .AsEnumerable()
                    .Select(a => (dynamic)a)
                    .ToList();
            }
            else if (metric == StatMetric.Day)
            {
                grouped = baseQuery
                    .Select(x => new { Key = x.DateCreated.DayOfWeek, x.LibraryName, x.Duration })
                    .GroupBy(x => x.Key)
                    .Select(g => new
                    {
                        Date = g.Key,
                        Libraries = g.GroupBy(x => x.LibraryName)
                                     .Select(lg => new
                                     {
                                         LibraryName = lg.Key,
                                         ActivityCount = lg.Count(),
                                         PlayDuration = lg.Sum(y => y.Duration)
                                     })
                                     .ToList()
                    })
                    .AsEnumerable()
                    .Select(a => (dynamic)a)
                    .ToList();
            }
            else // Hour
            {
                grouped = baseQuery
                    .Select(x => new { Key = x.DateCreated.Hour, x.LibraryName, x.Duration })
                    .GroupBy(x => x.Key)
                    .Select(g => new
                    {
                        Date = g.Key,
                        Libraries = g.GroupBy(x => x.LibraryName)
                                     .Select(lg => new
                                     {
                                         LibraryName = lg.Key,
                                         ActivityCount = lg.Count(),
                                         PlayDuration = lg.Sum(y => y.Duration)
                                     })
                                     .ToList()
                    })
                    .AsEnumerable()
                    .Select(a => (dynamic)a)
                    .ToList();
            }

            // Map to ChartStats model: Key = date, Stats = list of ChartStat (Legend, Count, PlayDuration)
            var result = new List<ChartStats>();
            foreach (var day in grouped)
            {
                var cs = new ChartStats
                {
                    Key = day.Date.ToString(dateFormat)
                };

                foreach (var lib in day.Libraries)
                {
                    cs.Stats.Add(new ChartStat
                    {
                        Legend = lib.LibraryName ?? "Unknown",
                        Count = lib.ActivityCount,
                        PlayDuration = lib.PlayDuration
                    });
                }

                result.Add(cs);
            }

            // Pad the filtered date range's start/end with zero values when they have no data
            if (metric == StatMetric.Date && result.Count > 0)
            {
                var legends = result.SelectMany(r => r.Stats).Select(s => s.Legend).Distinct().ToList();
                List<ChartStat> ZeroStats() => legends.Select(l => new ChartStat { Legend = l }).ToList();

                if (startDate.HasValue)
                {
                    string startKey = startDate.Value.ToString(dateFormat);
                    if (!result.Any(r => r.Key == startKey))
                    {
                        result.Insert(0, new ChartStats { Key = startKey, Stats = ZeroStats() });
                    }
                }

                if (endDate.HasValue)
                {
                    string endKey = endDate.Value.ToString(dateFormat);
                    if (!result.Any(r => r.Key == endKey))
                    {
                        result.Add(new ChartStats { Key = endKey, Stats = ZeroStats() });
                    }
                }
            }

            return result;
        }

        // Total size per library per day, from the snapshots each full sync saves. Days without a snapshot repeat the
        // last known size; an archived library's line ends at its last snapshot. The filter applies to the snapshots,
        // e.g. Date>=2026-09-05,Date<=2026-12-04 (UTC days) or LibraryId=... for one library; the chart spans the
        // first to the last matching snapshot.
        // Week and Month return one point per period: its size on the period's last day (or the last snapshot's, if sooner),
        // keyed by the week's Monday (yyyy-MM-dd) or the month (yyyy-MM).
        [HttpGet("LibrarySizeTrends", Name = "LibrarySizeTrends")]
        public List<ChartStats> GetLibrarySizeTrends([FromQuery] GridifyQuery query, string? ServerId, TrendInterval interval = TrendInterval.Day)
        {
            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            var visibleLibraries = context.Libraries.VisibleTo(HttpContext.User, context)
                .Where(l => l.ServerId == ServerId && !context.ExcludedLibraries.Any(el => el.ServerId == l.ServerId && el.LibraryId == l.Id));

            var snapshots = context.LibrarySizeHistory
                .Where(h => h.ServerId == ServerId)
                .ApplyFiltering(query)
                .Join(visibleLibraries,
                      h => new { h.ServerId, h.LibraryId },
                      l => new { l.ServerId, LibraryId = l.Id },
                      (h, l) => new { h.LibraryId, l.Name, l.archived, h.Date, h.Size, h.ItemCount })
                .OrderBy(h => h.Date)
                .ToList();

            var libraries = snapshots
                .GroupBy(s => s.LibraryId)
                .Select(g => new { Id = g.Key, g.First().Name, g.First().archived })
                .ToList();

            var result = new List<ChartStats>();
            if (snapshots.Count == 0)
            {
                return result;
            }

            var byLibrary = snapshots.GroupBy(s => s.LibraryId).ToDictionary(g => g.Key, g => g.ToList());
            DateOnly firstDay = snapshots[0].Date;
            DateOnly lastDay = snapshots[^1].Date;

            string PeriodKey(DateOnly day) => interval switch
            {
                TrendInterval.Week => day.AddDays(-(((int)day.DayOfWeek + 6) % 7)).ToString("yyyy-MM-dd"),
                TrendInterval.Month => day.ToString("yyyy-MM"),
                _ => day.ToString("yyyy-MM-dd")
            };

            for (DateOnly day = firstDay; day <= lastDay; day = day.AddDays(1))
            {
                // Only the last day of each period becomes a point
                string key = PeriodKey(day);
                if (day < lastDay && PeriodKey(day.AddDays(1)) == key)
                {
                    continue;
                }

                var cs = new ChartStats { Key = key };

                foreach (var library in libraries)
                {
                    if (!byLibrary.TryGetValue(library.Id, out var history))
                    {
                        continue;
                    }

                    var latest = history.LastOrDefault(h => h.Date <= day);
                    if (latest == null || (library.archived && day > history[^1].Date))
                    {
                        continue;
                    }

                    cs.Stats.Add(new ChartStat
                    {
                        Legend = library.Name,
                        Count = latest.ItemCount,
                        Size = latest.Size
                    });
                }

                result.Add(cs);
            }

            return result;
        }

        // Reads the DateCreated lower/upper bounds out of a Gridify filter, e.g. "DateCreated>=2026-11-01T00:00:00+02:00",
        // as days in the offset they were sent with, plus that offset (the lower bound's when both are given; UTC when none)
        private static (DateTime? Start, DateTime? End, TimeSpan Offset) GetDateCreatedRange(string? filter)
        {
            DateTime? start = null;
            DateTime? end = null;
            TimeSpan? startOffset = null;
            TimeSpan? endOffset = null;
            if (string.IsNullOrWhiteSpace(filter))
            {
                return (start, end, TimeSpan.Zero);
            }

            var matches = System.Text.RegularExpressions.Regex.Matches(
                filter, @"DateCreated\s*(>=|<=|>|<)\s*([^,|)]+)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            foreach (System.Text.RegularExpressions.Match match in matches)
            {
                if (!DateTimeOffset.TryParse(match.Groups[2].Value.Trim(), System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                {
                    continue;
                }

                // Wall-clock time in the offset it was sent with
                var value = parsed.DateTime;

                switch (match.Groups[1].Value)
                {
                    case ">=":
                    case ">":
                        start = value.Date;
                        startOffset = parsed.Offset;
                        break;
                    case "<=":
                        end = value.Date;
                        endOffset = parsed.Offset;
                        break;
                    case "<":
                        // Exclusive upper bound at midnight means the previous day is the last one included
                        end = value.TimeOfDay == TimeSpan.Zero ? value.Date.AddDays(-1) : value.Date;
                        endOffset = parsed.Offset;
                        break;
                }
            }

            return (start, end, startOffset ?? endOffset ?? TimeSpan.Zero);
        }

        [HttpGet("CodecStats", Name = "CodecStats")]
        public List<CountModelWithSize<string>> GetCodecStats([FromQuery] GridifyQuery query, string? ServerId)
        {
            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            List<ItemTypes> excludedTypes = new List<ItemTypes>() {
                 ItemTypes.Series,
                 ItemTypes.Season,
                 ItemTypes.Unknown,
                 ItemTypes.Trailer,
                 ItemTypes.MusicAlbum
            };

            return context.Items.VisibleTo(HttpContext.User, context)
                .Where(item => !excludedTypes.Contains(item.Type) && item.ServerId == ServerId)
                .ApplyFiltering(query)
                .GroupBy(item => item.Codec)
                .Select(group => new CountModelWithSize<string>
                {
                    Name = group.Key,
                    Count = group.Count(),
                    Size = group.Sum(x => x.Size),

                })
                .ToList();
        }

        [HttpGet("ResolutionStats", Name = "ResolutionStats")]
        public List<CountModelWithSize<string>> GetResolutionStats([FromQuery] GridifyQuery query, string? ServerId)
        {
            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            List<ItemTypes> excludedTypes = new List<ItemTypes>() {
                 ItemTypes.Series,
                 ItemTypes.Season,
                 ItemTypes.Unknown,
                 ItemTypes.Trailer,
                 ItemTypes.MusicAlbum
            };

            return context.Items.VisibleTo(HttpContext.User, context)
                .Where(item => !excludedTypes.Contains(item.Type) && item.ServerId == ServerId)
                .ApplyFiltering(query)
                .GroupBy(item => item.Resolution)
                .Select(group => new CountModelWithSize<string>
                {
                    Name = group.Key,
                    Count = group.Count(),
                    Size = group.Sum(x => x.Size)

                })
                .ToList();
        }

        [HttpGet("GenreStats", Name = "GenreStats")]
        [DefaultGridifyOrder(nameof(GenreStats.PlayCount), true)]
        [DefaultGridifyPageSize(5)]
        public IQueryable<GenreStats> GetGenreStats([FromQuery] GridifyQuery query, string? ServerId)
        {
            // Non-admins (remote Jellyfin logins) only see their own plays
            var visibleActivity = context.Activity.VisibleTo(HttpContext.User, context);

            if (!HttpContext.User.IsAdministrator() || ServerId == null)
            {
                ServerId = HttpContext.User.GetServerId();
            }

            return visibleActivity
                  .Where(a => a.ServerId == ServerId)
                  .Join(
                      context.Items,
                      activity => activity.ItemId,
                      item => item.Id,
                      (activity, item) => new { activity, item })
                  .ApplyFiltering(query)
                  .Select(x => new
                  {
                      x.activity.Duration,
                      x.item.Genres
                  })
                  .AsEnumerable()
                  .Where(x => x.Genres.Count > 0)
                  .SelectMany(
                      x => x.Genres,
                      (x, genre) => new { Genre = genre, x.Duration })
                  .GroupBy(x => x.Genre)
                  .Select(g => new GenreStats
                  {
                      Name = g.Key,
                      PlayCount = g.Count(),
                      PlayDuration = g.Sum(x => (long?)x.Duration) ?? 0
                  })
                  .OrderBy(x => x.Name)
                  .AsQueryable();
        }

    }

}
