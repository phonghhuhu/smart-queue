using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
namespace SmartQueue.Server.Modules.Queue;

public sealed class QueueDeadlineWorker(IServiceScopeFactory scopes, ILogger<QueueDeadlineWorker> log)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<QueueDeadlines>().RunAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Xử lý mốc giờ thất bại, sẽ thử lại");
            }
        } while (await timer.WaitForNextTickAsync(ct));
    }
}
