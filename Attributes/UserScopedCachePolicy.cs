using Jellystat_API_Core.Extensions;
using Microsoft.AspNetCore.OutputCaching;

namespace Jellystat_API_Core.Attributes
{
    /// <summary>
    /// Output cache policy for read endpoints whose result depends on who is asking.
    /// The built-in default policy skips authenticated requests, so this one enables caching for them and adds everything
    /// that decides what a caller may see to the cache key. Only use it on endpoints that read nothing else from the user.
    /// Entries are evicted by tag when data changes (see EvictOutputCacheAttribute and the tasks); the expiry is a backstop.
    /// </summary>
    public class UserScopedCachePolicy : IOutputCachePolicy
    {
        public const string Name = "UserScoped";
        public const string Tag = "jellystat-data";

        public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            var user = context.HttpContext.User;

            context.EnableOutputCaching = true;
            context.AllowCacheLookup = true;
            context.AllowCacheStorage = true;
            context.AllowLocking = true;
            context.ResponseExpirationTimeSpan = TimeSpan.FromMinutes(5);
            context.Tags.Add(Tag);

            context.CacheVaryByRules.QueryKeys = "*";
            context.CacheVaryByRules.VaryByValues["server"] = user.GetServerId();
            context.CacheVaryByRules.VaryByValues["scope"] = user.GetScopedUserId() ?? string.Empty;
            // Admins and read-only API keys both have no scoped user, but only admins may pick another ServerId
            context.CacheVaryByRules.VaryByValues["admin"] = user.IsAdministrator().ToString();

            return ValueTask.CompletedTask;
        }

        public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

        public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            if (context.HttpContext.Response.StatusCode != StatusCodes.Status200OK)
            {
                context.AllowCacheStorage = false;
            }

            return ValueTask.CompletedTask;
        }
    }
}
