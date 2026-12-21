namespace Lingarr.Server.Services.Translation.Streaming;

/// <summary>
/// Turns "part of a batch has arrived" into the request's overall progress percentage, using the same
/// arithmetic as the authoritative update after the batch, so a fully streamed batch lands on exactly the
/// value the batch is about to be given.
/// </summary>
internal static class StreamedProgressMapper
{
    /// <summary>
    /// With deferred repair on, the batches only fill this share of the bar; the repair pass takes the rest.
    /// </summary>
    public const double DeferredRepairProgressShare = 0.95;

    /// <summary>
    /// A streamed value never reaches 100%: the request is not finished until the batch has been validated
    /// and saved, which happens after its last line arrives.
    /// </summary>
    public const int HighestStreamedPercent = 99;

    /// <summary>
    /// How much of a batch has arrived. Models sometimes send more items than were asked for, so the
    /// result stops at 1 rather than overshooting.
    /// </summary>
    public static double ToBatchFraction(int linesReceived, int linesExpected)
    {
        if (linesExpected <= 0)
        {
            return 0.0;
        }

        return Math.Clamp(linesReceived, 0, linesExpected) / (double)linesExpected;
    }

    /// <summary>
    /// The request's overall progress, as a whole percent, while part of a batch has arrived.
    /// </summary>
    /// <param name="processedBefore">Lines finished in earlier batches.</param>
    /// <param name="batchFractionReceived">How much of this batch has arrived, from 0 to 1.</param>
    /// <param name="batchSize">Lines in this batch.</param>
    /// <param name="totalLines">Lines the whole request translates.</param>
    /// <param name="usesDeferredRepair">Whether a repair pass follows the batches.</param>
    public static int ToPercent(
        int processedBefore,
        double batchFractionReceived,
        int batchSize,
        int totalLines,
        bool usesDeferredRepair)
    {
        if (totalLines <= 0)
        {
            return 0;
        }

        var received = Math.Clamp(batchFractionReceived, 0.0, 1.0);
        var overall = (processedBefore + received * batchSize) / totalLines;
        var scaled = usesDeferredRepair ? overall * DeferredRepairProgressShare : overall;

        return Math.Min((int)(scaled * 100), HighestStreamedPercent);
    }
}
