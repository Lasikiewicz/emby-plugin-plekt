using System.Net;
using System.Text;
using System.Text.Json;
using MediaBrowser.Model.Logging;
using MediaBrowser.Model.Serialization;

namespace Emby.Plugin.Plekt.Tests;

public sealed class FakeLogger : ILogger
{
    private readonly object _lock = new();
    public List<(LogSeverity Severity, string Message)> Entries { get; } = new();

    private void Add(LogSeverity severity, string message, object[]? args)
    {
        var text = args is { Length: > 0 } ? string.Format(message, args) : message;
        lock (_lock) Entries.Add((severity, text));
    }

    public IReadOnlyList<string> Messages(LogSeverity severity)
    {
        lock (_lock) return Entries.Where(e => e.Severity == severity).Select(e => e.Message).ToList();
    }

    public IReadOnlyList<string> AllMessages()
    {
        lock (_lock) return Entries.Select(e => e.Message).ToList();
    }

    public void Info(string message, params object[] paramList) => Add(LogSeverity.Info, message, paramList);
    public void Info(ReadOnlyMemory<char> message) => Add(LogSeverity.Info, message.ToString(), null);
    public void Error(string message, params object[] paramList) => Add(LogSeverity.Error, message, paramList);
    public void Error(ReadOnlyMemory<char> message) => Add(LogSeverity.Error, message.ToString(), null);
    public void Warn(string message, params object[] paramList) => Add(LogSeverity.Warn, message, paramList);
    public void Warn(ReadOnlyMemory<char> message) => Add(LogSeverity.Warn, message.ToString(), null);
    public void Debug(string message, params object[] paramList) => Add(LogSeverity.Debug, message, paramList);
    public void Debug(ReadOnlyMemory<char> message) => Add(LogSeverity.Debug, message.ToString(), null);
    public void Fatal(string message, params object[] paramList) => Add(LogSeverity.Fatal, message, paramList);
    public void ErrorException(string message, Exception exception, params object[] paramList) => Add(LogSeverity.Error, message, paramList);
    public void FatalException(string message, Exception exception, params object[] paramList) => Add(LogSeverity.Fatal, message, paramList);
    public void Log(LogSeverity severity, string message, params object[] paramList) => Add(severity, message, paramList);
    public void Log(LogSeverity severity, ReadOnlyMemory<char> message) => Add(severity, message.ToString(), null);
    public void LogMultiline(string message, LogSeverity severity, StringBuilder additionalContent) => Add(severity, message, null);
}

public sealed class FakeJson : IJsonSerializer
{
    public string SerializeToString(object obj) => JsonSerializer.Serialize(obj);
    public string SerializeToString(object obj, MediaBrowser.Model.Serialization.JsonSerializerOptions options) => JsonSerializer.Serialize(obj);
    public ReadOnlySpan<char> SerializeToSpan(object obj) => JsonSerializer.Serialize(obj);
    public void SerializeToStream(object obj, Stream stream) => JsonSerializer.Serialize(stream, obj);
    public void SerializeToStream(object obj, Stream stream, MediaBrowser.Model.Serialization.JsonSerializerOptions options) => JsonSerializer.Serialize(stream, obj);
    public void SerializeToFile(object obj, string file) => File.WriteAllText(file, JsonSerializer.Serialize(obj));
    public void SerializeToFile(object obj, string file, MediaBrowser.Model.Serialization.JsonSerializerOptions options) => File.WriteAllText(file, JsonSerializer.Serialize(obj));

    public object DeserializeFromBytes(ReadOnlySpan<byte> bytes, Type type) => throw new NotSupportedException();
    public T DeserializeFromBytes<T>(ReadOnlySpan<byte> bytes) => throw new NotSupportedException();
    public T DeserializeFromFile<T>(string file) where T : class => throw new NotSupportedException();
    public Task<object> DeserializeFromFileAsync(Type type, string file) => throw new NotSupportedException();
    public Task<T> DeserializeFromFileAsync<T>(string file) where T : class => throw new NotSupportedException();
    public object DeserializeFromSpan(ReadOnlySpan<char> text, Type type) => throw new NotSupportedException();
    public T DeserializeFromSpan<T>(ReadOnlySpan<char> text) => throw new NotSupportedException();
    public object DeserializeFromStream(Stream stream, Type type) => throw new NotSupportedException();
    public T DeserializeFromStream<T>(Stream stream) => throw new NotSupportedException();
    public Task<object> DeserializeFromStreamAsync(Stream stream, Type type) => throw new NotSupportedException();
    public Task<T> DeserializeFromStreamAsync<T>(Stream stream) => throw new NotSupportedException();
    public object DeserializeFromString(string json, Type type) => throw new NotSupportedException();
    public T DeserializeFromString<T>(string json) => throw new NotSupportedException();
    public void DeserializePartialJsonInto(string json, object obj) => throw new NotSupportedException();
}

public sealed class FakeHandler : HttpMessageHandler
{
    private readonly object _lock = new();
    public List<string> Bodies { get; } = new();
    public List<Uri> Uris { get; } = new();
    public Func<int, HttpResponseMessage>? Respond { get; set; }
    public Func<int, bool> Throw { get; set; } = _ => false;
    private int _calls;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        int n;
        lock (_lock)
        {
            n = _calls++;
            Bodies.Add(body);
            Uris.Add(request.RequestUri!);
        }
        if (Throw(n)) throw new HttpRequestException("boom to " + request.RequestUri);
        return Respond?.Invoke(n) ?? new HttpResponseMessage(HttpStatusCode.OK);
    }
}
