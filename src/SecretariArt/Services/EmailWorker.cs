namespace SecretariArt.Services;

// Every minute: sends what the outbox holds (EmailOutboxSender) and clears the bodies of old emails. Two app instances
// may both run it: the outbox's claim keeps them from sending one email twice. Switched off with
// Email:RunInBackground=false (the tests do, and call EmailOutboxSender themselves).
public class EmailWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<EmailWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Email:RunInBackground", true))
        {
            return;
        }

        // Let start-up (migrations, seeding) finish first.
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        using var timer = new PeriodicTimer(Every);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Sending queued emails failed; trying again in a minute.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = scopes.CreateScope();
        var outbox = scope.ServiceProvider.GetRequiredService<EmailOutboxSender>();

        OutboxRun run = await outbox.SendDueAsync(stoppingToken);
        if (run.Sent + run.Retrying + run.Failed > 0)
        {
            logger.LogInformation("Queued emails: {Sent} sent, {Retrying} to try again, {Failed} given up.", run.Sent, run.Retrying, run.Failed);
        }
        int cleared = await outbox.ClearOldBodiesAsync(stoppingToken);
        if (cleared > 0)
        {
            logger.LogInformation("Cleared the text of {Count} emails older than {Days} days.", cleared, EmailOutboxSender.KeepBodies.TotalDays);
        }
    }
}
