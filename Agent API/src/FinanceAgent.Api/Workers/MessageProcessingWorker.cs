using FinanceAgent.Application.Abstractions;
using FinanceAgent.Application.Messaging;

namespace FinanceAgent.Api.Workers;

/// <summary>
/// The consumer side of the queue. Runs for the lifetime of the app and processes messages ONE AT A TIME,
/// in arrival order — the local LLM can only run one generation efficiently anyway.
/// </summary>
internal sealed partial class MessageProcessingWorker(
    IIncomingMessageQueue queue,
    IMessageProcessor processor,
    ILogger<MessageProcessingWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        LogStarted();
        await foreach (var message in queue.ReadAllAsync(stoppingToken))
        {
            try
            {
                await processor.ProcessAsync(message, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // One bad message must never stop the worker.
                LogFailed(ex, message.MessageId);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Message worker started")]
    private partial void LogStarted();

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled error processing message {MessageId}")]
    private partial void LogFailed(Exception ex, string messageId);
}
