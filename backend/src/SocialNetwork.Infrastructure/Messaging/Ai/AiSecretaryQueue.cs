using System.Threading.Channels;
using SocialNetwork.Application.Content.Messaging.RoomMessages;

namespace SocialNetwork.Infrastructure.Messaging.Ai;

public sealed class AiSecretaryQueue : IAiSecretaryQueue
{
    private readonly Channel<AiSecretaryRequest> _channel =
        Channel.CreateBounded<AiSecretaryRequest>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

    public ChannelReader<AiSecretaryRequest> Reader => _channel.Reader;

    public bool TryEnqueue(AiSecretaryRequest request) => _channel.Writer.TryWrite(request);
}
