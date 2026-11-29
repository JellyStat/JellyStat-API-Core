using Jellystat_API_Core.Data;
using Jellystat_API_Core.Data.Schema.Views;
using System.Security.Claims;
using ActivityEntity = Jellystat_API_Core.Data.Schema.Activity;
using ItemsEntity = Jellystat_API_Core.Data.Schema.Items;
using LibrariesEntity = Jellystat_API_Core.Data.Schema.Libraries;
using UsersEntity = Jellystat_API_Core.Data.Schema.Users;

namespace Jellystat_API_Core.Extensions
{
    /// <summary>
    /// Limits queries to what the caller may see: everything for admins and server-wide API keys,
    /// only their own rows for remote (Jellyfin/Emby) logins, in the libraries they may view there.
    /// See ClaimsPrincipalExtensions.GetScopedUserId and UserLibraries.
    /// </summary>
    public static class ActivityScopeExtensions
    {
        public static IQueryable<ActivityEntity> VisibleTo(this IQueryable<ActivityEntity> source, ClaimsPrincipal user, ApplicationDbContext context)
        {
            string? userId = user.GetScopedUserId();
            if (userId == null) return source;

            // Plays of items that are no longer in any library stay visible
            return source.Where(a => a.UserId == userId
                && !context.Items.Any(i => i.Id == a.ItemId
                    && !context.UserLibraries.Any(ul => ul.UserId == userId && ul.ServerId == i.ServerId && ul.LibraryId == i.LibraryId)));
        }

        public static IQueryable<UsersEntity> VisibleTo(this IQueryable<UsersEntity> source, ClaimsPrincipal user)
        {
            string? userId = user.GetScopedUserId();
            return userId == null ? source : source.Where(u => u.Id == userId);
        }

        public static IQueryable<LibrariesEntity> VisibleTo(this IQueryable<LibrariesEntity> source, ClaimsPrincipal user, ApplicationDbContext context)
        {
            string? userId = user.GetScopedUserId();
            return userId == null ? source : source.Where(l =>
                context.UserLibraries.Any(ul => ul.UserId == userId && ul.ServerId == l.ServerId && ul.LibraryId == l.Id));
        }

        public static IQueryable<ItemsEntity> VisibleTo(this IQueryable<ItemsEntity> source, ClaimsPrincipal user, ApplicationDbContext context)
        {
            string? userId = user.GetScopedUserId();
            return userId == null ? source : source.Where(i =>
                context.UserLibraries.Any(ul => ul.UserId == userId && ul.ServerId == i.ServerId && ul.LibraryId == i.LibraryId));
        }

        public static IQueryable<ItemsWithParentData> VisibleTo(this IQueryable<ItemsWithParentData> source, ClaimsPrincipal user, ApplicationDbContext context)
        {
            string? userId = user.GetScopedUserId();
            return userId == null ? source : source.Where(i =>
                context.UserLibraries.Any(ul => ul.UserId == userId && ul.ServerId == i.ServerId && ul.LibraryId == i.LibraryId));
        }
    }
}
