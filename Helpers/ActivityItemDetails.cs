using Jellystat_API_Core.Data;
using Jellystat_API_Core.Enums;
using Microsoft.EntityFrameworkCore;

namespace Jellystat_API_Core.Helpers
{
    public static class ActivityItemDetails
    {
        /// <summary>
        /// Fills the runtime and item type of activity rows that don't have them, such as history imported from
        /// Jellystat v1, using the synced library. Values already recorded are kept.
        /// </summary>
        public static Task<int> FillMissingAsync(ApplicationDbContext context, CancellationToken cancellationToken) =>
            context.Activity
                .Where(a => (a.RuntimeTicks == 0 && context.Items.Any(i => i.Id == a.ItemId && i.ServerId == a.ServerId && i.Duration > 0))
                    || (a.ItemType == null && context.Items.Any(i => i.Id == a.ItemId && i.ServerId == a.ServerId)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(a => a.RuntimeTicks, a => a.RuntimeTicks != 0
                        ? a.RuntimeTicks
                        : context.Items.Where(i => i.Id == a.ItemId && i.ServerId == a.ServerId).Select(i => i.Duration).FirstOrDefault())
                    .SetProperty(a => a.ItemType, a => a.ItemType
                        ?? context.Items.Where(i => i.Id == a.ItemId && i.ServerId == a.ServerId).Select(i => (ItemTypes?)i.Type).FirstOrDefault()),
                    cancellationToken);
    }
}
