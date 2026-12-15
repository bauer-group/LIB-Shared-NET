using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using BAUERGROUP.Shared.Core.ErrorTracking;
using BAUERGROUP.Shared.Core.Logging;
using NLog;
using Sentry;
using Sentry.NLog;

namespace BAUERGROUP.Shared.Test.Core;

/// <summary>
/// Sentry 7: the NLog target no longer starts the SDK, so BGLogger.Configuration.ErrorTracking starts it through
/// BGErrorTracking, and BGErrorTracking.Init takes it over. The events go to an in-process ingest endpoint that
/// records the envelope items, as Bugsink or Sentry would receive them.
/// </summary>
/// <remarks>The Sentry SDK and LogManager are process-global: BGLogger collection, state restored in finally.</remarks>
[Collection("BGLogger")]
public class ErrorTrackingSdkTests
{
    private static BGLoggerConfiguration Configuration => BGLogger.Configuration;

    [Fact]
    public void LoggerErrorTracking_ShouldStartTheSdk_DeliverErrorsAsEvents_AndStopTheSdkWhenDisabled()
    {
        using var ingest = new FakeIngest();
        var saved = SaveLoggerSettings();

        try
        {
            Configuration.SentryDsn = ingest.Dsn;
            Configuration.SentryEnvironment = "logger-test";
            Configuration.SentryCacheDirectoryPath = null;

            Configuration.ErrorTracking = true;

            BGErrorTracking.IsLoggerSdkRunning.Should().BeTrue();
            BGErrorTracking.IsInitialized.Should().BeFalse();
            SentrySdk.IsEnabled.Should().BeTrue();
            Configuration.Targets.FindTargetByName<SentryTarget>("ERRORTRACKING")!.Options.MinimumLogLevel
                .Should().Be(LogLevel.Off, "Sentry 7 would otherwise send Info and above as structured logs");

            BGLogger.Info("informational entry, a breadcrumb only");
            BGLogger.Error(new InvalidOperationException("logger path"), "error from the logger");
            SentrySdk.Flush(TimeSpan.FromSeconds(10));

            var envelope = ingest.WaitForEvent("logger path");
            envelope.Event.GetProperty("environment").GetString().Should().Be("logger-test");
            envelope.Event.GetProperty("level").GetString().Should().Be("error");
            ingest.ItemTypes.Should().NotContain("log");
        }
        finally
        {
            Configuration.ErrorTracking = false;
            RestoreLoggerSettings(saved);
        }

        BGErrorTracking.IsLoggerSdkRunning.Should().BeFalse();
        SentrySdk.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void ErrorTrackingInit_ShouldTakeOverTheLoggerSdk_AndDisablingTheLoggerShouldKeepItRunning()
    {
        using var ingest = new FakeIngest();
        var saved = SaveLoggerSettings();
        var savedCacheDirectory = BGErrorTracking.Configuration.CacheDirectoryPath;

        try
        {
            Configuration.SentryDsn = ingest.Dsn;
            Configuration.SentryCacheDirectoryPath = null;
            BGErrorTracking.Configuration.CacheDirectoryPath = null;

            Configuration.ErrorTracking = true;
            BGErrorTracking.IsLoggerSdkRunning.Should().BeTrue();

            BGErrorTracking.Init(ingest.Dsn, options => options.Environment = "init-test");

            BGErrorTracking.IsInitialized.Should().BeTrue();
            BGErrorTracking.IsLoggerSdkRunning.Should().BeFalse();

            // The logger target now captures through the SDK that Init started (its BeforeSend adds the tag)
            BGLogger.Error(new InvalidOperationException("after takeover"), "error after Init");
            BGErrorTracking.CaptureException(new InvalidOperationException("direct capture"));
            BGErrorTracking.Flush(TimeSpan.FromSeconds(10));

            var fromLogger = ingest.WaitForEvent("after takeover");
            fromLogger.Event.GetProperty("environment").GetString().Should().Be("init-test");
            fromLogger.Event.GetProperty("tags").GetProperty("application").GetString().Should().NotBeNullOrEmpty();
            ingest.WaitForEvent("direct capture").Event.GetProperty("environment").GetString().Should().Be("init-test");

            Configuration.ErrorTracking = false;
            SentrySdk.IsEnabled.Should().BeTrue("the logger must not stop an SDK it did not start");

            // Enabling again reuses the running SDK instead of replacing it
            Configuration.ErrorTracking = true;
            BGErrorTracking.IsLoggerSdkRunning.Should().BeFalse();
        }
        finally
        {
            Configuration.ErrorTracking = false;
            BGErrorTracking.Close();
            BGErrorTracking.Configuration.CacheDirectoryPath = savedCacheDirectory;
            RestoreLoggerSettings(saved);
        }

        SentrySdk.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void LoggerErrorTracking_WithInvalidDsn_ShouldThrowAndStayDisabled()
    {
        var saved = SaveLoggerSettings();

        try
        {
            Configuration.SentryDsn = "not a dsn";

            Action act = () => Configuration.ErrorTracking = true;

            act.Should().Throw<ArgumentException>();
            Configuration.ErrorTracking.Should().BeFalse();
            BGErrorTracking.IsLoggerSdkRunning.Should().BeFalse();
        }
        finally
        {
            Configuration.ErrorTracking = false;
            RestoreLoggerSettings(saved);
        }
    }

    private static (string? Dsn, string Environment, string? CacheDirectory) SaveLoggerSettings() =>
        (Configuration.SentryDsn, Configuration.SentryEnvironment, Configuration.SentryCacheDirectoryPath);

    private static void RestoreLoggerSettings((string? Dsn, string Environment, string? CacheDirectory) saved)
    {
        Configuration.SentryDsn = saved.Dsn;
        Configuration.SentryEnvironment = saved.Environment;
        Configuration.SentryCacheDirectoryPath = saved.CacheDirectory;
    }

    /// <summary>
    /// Minimal Sentry envelope endpoint (POST /api/{project}/envelope/) that records every item.
    /// </summary>
    private sealed class FakeIngest : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly ConcurrentQueue<JsonElement> _events = new();
        private readonly ConcurrentQueue<string> _itemTypes = new();

        public FakeIngest()
        {
            var port = FreePort();
            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            Dsn = $"http://publickey@localhost:{port}/1";
            _ = Task.Run(ServeAsync);
        }

        public string Dsn { get; }

        public IReadOnlyCollection<string> ItemTypes => _itemTypes.ToArray();

        public (JsonElement Event, IReadOnlyCollection<string> ItemTypes) WaitForEvent(string exceptionMessage)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                foreach (var sentryEvent in _events)
                {
                    if (sentryEvent.GetRawText().Contains(exceptionMessage, StringComparison.Ordinal))
                        return (sentryEvent, ItemTypes);
                }

                Thread.Sleep(50);
            }

            throw new TimeoutException($"No event with \"{exceptionMessage}\" arrived. Item types: {string.Join(", ", ItemTypes)}");
        }

        private async Task ServeAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException or InvalidOperationException)
                {
                    return;
                }

                try
                {
                    Record(ReadBody(context.Request));
                    context.Response.StatusCode = 200;
                }
                catch (Exception)
                {
                    context.Response.StatusCode = 400;
                }

                context.Response.Close();
            }
        }

        private static byte[] ReadBody(HttpListenerRequest request)
        {
            using var body = new MemoryStream();
            Stream input = request.InputStream;
            if (string.Equals(request.Headers["Content-Encoding"], "gzip", StringComparison.OrdinalIgnoreCase))
                input = new GZipStream(input, CompressionMode.Decompress);
            input.CopyTo(body);
            return body.ToArray();
        }

        // Envelope: header line, then per item a header line and a payload of "length" bytes (or up to the newline)
        private void Record(byte[] envelope)
        {
            var position = NextLine(envelope, 0, out _);
            while (position < envelope.Length)
            {
                position = NextLine(envelope, position, out var headerLine);
                if (headerLine.Length == 0)
                    continue;

                using var header = JsonDocument.Parse(headerLine);
                var type = header.RootElement.GetProperty("type").GetString() ?? "";
                _itemTypes.Enqueue(type);

                byte[] payload;
                if (header.RootElement.TryGetProperty("length", out var length))
                {
                    payload = envelope.AsSpan(position, length.GetInt32()).ToArray();
                    position += length.GetInt32();
                    if (position < envelope.Length && envelope[position] == (byte)'\n')
                        position++;
                }
                else
                {
                    position = NextLine(envelope, position, out payload);
                }

                if (type == "event")
                    _events.Enqueue(JsonDocument.Parse(payload).RootElement.Clone());
            }
        }

        private static int NextLine(byte[] data, int start, out byte[] line)
        {
            var end = Array.IndexOf(data, (byte)'\n', start);
            if (end < 0)
                end = data.Length;
            line = data.AsSpan(start, end - start).ToArray();
            return Math.Min(end + 1, data.Length);
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        public void Dispose()
        {
            _listener.Close();
        }
    }
}
