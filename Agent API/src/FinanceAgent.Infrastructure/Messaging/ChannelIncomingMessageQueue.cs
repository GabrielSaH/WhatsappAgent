using System.Threading.Channels;
using FinanceAgent.Application.Abstractions;
using FinanceAgent.Domain.Messaging;
using Microsoft.Extensions.Options;

namespace FinanceAgent.Infrastructure.Messaging;

/// <summary>
/// In-process producer/consumer queue built on System.Threading.Channels (bounded, async, lock-free).
/// Many producers (HTTP requests), one consumer (the background worker) → messages are answered in arrival order.
/// </summary>
internal sealed class ChannelIncomingMessageQueue : IIncomingMessageQueue
{
    private readonly Channel<IncomingMessage> _channel;

    public ChannelIncomingMessageQueue(IOptions<QueueOptions> options)
    {
        _channel = Channel.CreateBounded<IncomingMessage>(new BoundedChannelOptions(options.Value.Capacity)
        {
            FullMode = BoundedChannelFullMode.Wait, // TryWrite returns false when full → caller answers 503
            SingleReader = true,
            SingleWriter = false,
        });
    }

    public bool TryEnqueue(IncomingMessage message) => _channel.Writer.TryWrite(message);

    public IAsyncEnumerable<IncomingMessage> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);

    public int Count => _channel.Reader.Count;
}
