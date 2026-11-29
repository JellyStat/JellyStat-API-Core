using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.OutputCaching;

namespace Jellystat_API_Core.Attributes
{
    /// <summary>
    /// Clears the responses cached by UserScopedCachePolicy once the action has run, before its response is sent.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
    public class EvictOutputCacheAttribute : ActionFilterAttribute
    {
        public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            await next();

            await context.HttpContext.RequestServices.GetRequiredService<IOutputCacheStore>()
                .EvictByTagAsync(UserScopedCachePolicy.Tag, CancellationToken.None);
        }
    }
}
