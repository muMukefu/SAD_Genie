namespace Genie.Api.Services;

/// <summary>
/// 每 5 分钟（可配置）执行一次提醒遗漏校验。
/// </summary>
public class ReminderSweepJob : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReminderSweepJob> _logger;
    private readonly TimeSpan _interval;

    public ReminderSweepJob(IServiceScopeFactory scopeFactory, IConfiguration configuration,
        ILogger<ReminderSweepJob> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
        var minutes = configuration.GetValue("Reminder:SweepIntervalMinutes", 5);
        _interval = TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 60));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_interval);
        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var sweepService = scope.ServiceProvider.GetRequiredService<IReminderSweepService>();
                await sweepService.SweepAsync(stoppingToken);
                _logger.LogDebug("提醒遗漏校验完成，下次执行间隔 {Interval}", _interval);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogError(exception, "提醒遗漏校验任务执行失败");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
