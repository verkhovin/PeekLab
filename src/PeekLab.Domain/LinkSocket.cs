using System.Net.WebSockets;
using System.Text.Json;

namespace PeekLab.Domain;

public static class LinkSocket
{
    /// <summary>Reads one whole message, or null when the other side closed the link.</summary>
    public static async Task<T?> ReadMessage<T>(this WebSocket socket, CancellationToken stop) where T : class
    {
        using var all = new MemoryStream();
        var buffer = new byte[16 * 1024];
        while (true)
        {
            var part = await socket.ReceiveAsync(buffer.AsMemory(), stop);
            if (part.MessageType == WebSocketMessageType.Close) return null;
            all.Write(buffer, 0, part.Count);
            if (all.Length > Link.MaxMessageBytes) throw new InvalidDataException("The message is too large.");
            if (!part.EndOfMessage) continue;
            return JsonSerializer.Deserialize<T>(all.GetBuffer().AsSpan(0, (int)all.Length), Link.Json);
        }
    }
}
