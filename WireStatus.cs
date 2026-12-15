using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Server.Kestrel.Core;

// Accept both old numeric profiles and literal status tokens (including the empty string).
class StatusText : JsonConverter<string>
{
    public override bool HandleNull => true;
    public override string Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Null => "",
            JsonTokenType.String => reader.GetString()!,
            JsonTokenType.Number => JsonElement.ParseValue(ref reader).GetRawText(),
            _ => throw new JsonException("Use a status string or number")
        };

    public static bool Standard(string value, out int status) =>
        int.TryParse(value, out status) && status is >= 200 and <= 599 && status.ToString() == value;

    public override void Write(Utf8JsonWriter writer, string value, JsonSerializerOptions options)
    {
        if (Standard(value, out var n)) writer.WriteNumberValue(n);
        else writer.WriteStringValue(value);
    }
}

// Kestrel owns framing, headers, TLS and request parsing. On an intentionally malformed
// response, replace only the first line of the plaintext HTTP/1.x stream before encryption.
sealed class WireStatus(PipeWriter inner) : PipeWriter
{
    static readonly ConcurrentDictionary<string, WireStatus> writers = new();
    sealed record Transport(PipeReader Input, PipeWriter Output) : IDuplexPipe;

    public static void Install(ListenOptions listener)
    {
        listener.Protocols = HttpProtocols.Http1;
        listener.Use(next => async connection =>
        {
            var original = connection.Transport;
            var output = new WireStatus(original.Output);
            connection.Transport = new Transport(original.Input, output);
            writers[connection.ConnectionId] = output;
            try { await next(connection); }
            finally
            {
                writers.TryRemove(connection.ConnectionId, out _);
                connection.Transport = original;
            }
        });
    }

    public static void Set(HttpContext ctx, string token)
    {
        ctx.Response.Headers.Connection = "close";
        writers[ctx.Connection.Id].replacement = Encoding.UTF8.GetBytes("HTTP/1.1 " + token + " \r\n");
    }

    byte[]? replacement;
    readonly ArrayBufferWriter<byte> block = new();
    public override Memory<byte> GetMemory(int sizeHint = 0) => block.GetMemory(sizeHint);
    public override Span<byte> GetSpan(int sizeHint = 0) => block.GetSpan(sizeHint);
    public override void Advance(int bytes)
    {
        block.Advance(bytes);
        var span = block.WrittenSpan;
        if (replacement != null)
        {
            int end = span.IndexOf("\r\n"u8);
            if (end < 0) return;
            inner.Write(replacement);
            replacement = null;
            span = span[(end + 2)..];
        }
        if (!span.IsEmpty) inner.Write(span);
        block.ResetWrittenCount();
    }
    public override bool CanGetUnflushedBytes => inner.CanGetUnflushedBytes;
    public override long UnflushedBytes => inner.UnflushedBytes + block.WrittenCount;
    public override ValueTask<FlushResult> FlushAsync(CancellationToken ct = default) => inner.FlushAsync(ct);
    public override void CancelPendingFlush() => inner.CancelPendingFlush();
    public override void Complete(Exception? error = null) => inner.Complete(error);
}
