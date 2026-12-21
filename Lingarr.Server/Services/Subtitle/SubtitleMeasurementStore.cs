using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services.Subtitle;

internal static class SubtitleMeasurementStore
{
    /// <summary>
    /// Saves what was read from embedded tracks. Reading takes minutes, and a library sync can
    /// replace the rows meanwhile. The values are lost then and read again later; the rows are
    /// detached so that they do not break the next save.
    /// </summary>
    public static async Task SaveTrackMeasurementsAsync(this LingarrDbContext dbContext, ILogger logger)
    {
        try
        {
            await dbContext.SaveChangesAsync(CancellationToken.None);
        }
        catch (DbUpdateException ex)
        {
            logger.LogDebug(ex, "Could not store subtitle track measurements");
            foreach (var entry in dbContext.ChangeTracker.Entries<EmbeddedSubtitle>()
                         .Where(entry => entry.State == EntityState.Modified)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}
