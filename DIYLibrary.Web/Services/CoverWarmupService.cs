using System.Diagnostics;
using System.Reflection;
using DIYLibrary.Web.Data;

namespace DIYLibrary.Web.Services;

/// <summary>
/// Fills the cover cache after startup so the attract screen is not the first
/// thing to call Google Books. Image requests that arrive while this is running
/// share the same in-flight download.
/// </summary>
public sealed class CoverWarmupService : BackgroundService
{
    private readonly IBookRepository _books;
    private readonly ICoverImageService _covers;
    private readonly ILogger<CoverWarmupService> _logger;

    public CoverWarmupService(IBookRepository books, ICoverImageService covers, ILogger<CoverWarmupService> logger)
    {
        _books = books;
        _covers = covers;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // The test host boots this service. Warmup would call Google Books for
        // every seeded ISBN and make the suite depend on the network.
        if (RunningUnderTestHost())
        {
            return;
        }

        try
        {
            var started = Stopwatch.StartNew();
            var books = await _books.ListAsync(stoppingToken);
            await Parallel.ForEachAsync(
                books,
                new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = stoppingToken },
                async (book, cancellationToken) => await _covers.TryGetAsync(book, cancellationToken));
            _logger.LogInformation(
                "Cover cache warmed for {Count} books in {ElapsedMs} ms.",
                books.Count,
                started.ElapsedMilliseconds);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger.LogInformation(ex, "Cover warmup stopped.");
        }
    }

    private static bool RunningUnderTestHost()
    {
        var name = Assembly.GetEntryAssembly()?.GetName().Name ?? "";
        return name.Contains("testhost", StringComparison.OrdinalIgnoreCase)
            || name.Contains("xunit", StringComparison.OrdinalIgnoreCase);
    }
}
