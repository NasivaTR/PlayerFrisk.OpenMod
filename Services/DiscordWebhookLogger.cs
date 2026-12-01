using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace PlayerFrisk.OpenMod.Services
{
    internal sealed class WebhookLogEntry
    {
        public string WebhookUrl { get; set; } = string.Empty;
        public bool SilentMode { get; set; }
        public string Title { get; set; } = string.Empty;
        public int Color { get; set; }
        public string ActorLabel { get; set; } = string.Empty;
        public string ActorText { get; set; } = string.Empty;
        public string TargetText { get; set; } = string.Empty;
        public string? ItemText { get; set; }
        public string Mode { get; set; } = string.Empty;
        public string? DetailLabel { get; set; }
        public string? DetailText { get; set; }
        public DateTime TimestampUtc { get; set; }
    }

    internal sealed class DiscordWebhookLogger
    {
        private const int MaxQueueSize = 128;
        private const int RequestTimeoutSeconds = 5;
        private const int ConsecutiveFailuresToPause = 2;
        private const int PauseDurationSeconds = 120;

        private static readonly HttpClient Http = CreateHttpClient();

        private readonly ILogger _logger;
        private readonly ConcurrentQueue<WebhookLogEntry> _queue = new ConcurrentQueue<WebhookLogEntry>();
        private readonly object _stateLock = new object();
        private CancellationTokenSource _cts = new CancellationTokenSource();
        private int _workerRunning;
        private int _consecutiveFailures;
        private DateTime _pausedUntilUtc = DateTime.MinValue;
        private string _lastWebhookUrl = string.Empty;

        public DiscordWebhookLogger(ILogger logger)
        {
            _logger = logger;
        }

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(RequestTimeoutSeconds)
            };
            client.DefaultRequestHeaders.ExpectContinue = false;
            return client;
        }

        public void Enqueue(WebhookLogEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.WebhookUrl))
            {
                return;
            }

            string url = entry.WebhookUrl.Trim();
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return;
            }

            entry.WebhookUrl = url;

            CancellationToken token;
            lock (_stateLock)
            {
                if (!string.Equals(_lastWebhookUrl, url, StringComparison.Ordinal))
                {
                    _lastWebhookUrl = url;
                    _consecutiveFailures = 0;
                    _pausedUntilUtc = DateTime.MinValue;
                }
                else if (DateTime.UtcNow < _pausedUntilUtc)
                {
                    return;
                }

                token = _cts.Token;
            }

            while (_queue.Count >= MaxQueueSize && _queue.TryDequeue(out _))
            {
            }

            _queue.Enqueue(entry);

            if (Interlocked.CompareExchange(ref _workerRunning, 1, 0) == 0)
            {
                _ = Task.Run(() => ProcessQueueAsync(token));
            }
        }

        public void Shutdown()
        {
            CancellationTokenSource oldCts;
            lock (_stateLock)
            {
                oldCts = _cts;
                _cts = new CancellationTokenSource();
                _consecutiveFailures = 0;
                _pausedUntilUtc = DateTime.MinValue;
            }

            try
            {
                oldCts.Cancel();
            }
            catch
            {
                // Ignore cancellation exceptions on shutdown
            }
            oldCts.Dispose();

            while (_queue.TryDequeue(out _))
            {
            }
        }

        private async Task ProcessQueueAsync(CancellationToken shutdownToken)
        {
            try
            {
                while (!shutdownToken.IsCancellationRequested)
                {
                    if (!_queue.TryDequeue(out WebhookLogEntry? entry))
                    {
                        break;
                    }

                    bool isPaused;
                    lock (_stateLock)
                    {
                        isPaused = DateTime.UtcNow < _pausedUntilUtc;
                    }
                    if (isPaused)
                    {
                        continue;
                    }

                    string payload = BuildEmbedJson(entry);
                    bool delivered = await TrySendWithTimeoutAsync(entry.WebhookUrl, payload, entry.SilentMode, shutdownToken).ConfigureAwait(false);
                    if (!delivered)
                    {
                        bool pausedNow;
                        lock (_stateLock)
                        {
                            pausedNow = DateTime.UtcNow < _pausedUntilUtc;
                        }
                        if (pausedNow)
                        {
                            while (_queue.TryDequeue(out _))
                            {
                            }
                            break;
                        }
                    }

                    if (!_queue.IsEmpty)
                    {
                        await Task.Delay(250, shutdownToken).ConfigureAwait(false);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Expected on plugin unload
            }
            finally
            {
                Interlocked.Exchange(ref _workerRunning, 0);

                // Handle items queued right before worker exited
                bool pausedNow;
                lock (_stateLock)
                {
                    pausedNow = DateTime.UtcNow < _pausedUntilUtc;
                }
                if (!shutdownToken.IsCancellationRequested && !pausedNow && !_queue.IsEmpty &&
                    Interlocked.CompareExchange(ref _workerRunning, 1, 0) == 0)
                {
                    _ = Task.Run(() => ProcessQueueAsync(shutdownToken));
                }
            }
        }

        private async Task<bool> TrySendWithTimeoutAsync(string url, string payloadJson, bool silentMode, CancellationToken shutdownToken)
        {
            using var requestCts = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            requestCts.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));

            try
            {
                using var content = new StringContent(payloadJson, Encoding.UTF8, "application/json");
                using HttpResponseMessage response = await Http.PostAsync(url, content, requestCts.Token).ConfigureAwait(false);

                if (response.StatusCode == (HttpStatusCode)429)
                {
                    int retryMs = 1500;
                    if (response.Headers.RetryAfter?.Delta is TimeSpan delta)
                    {
                        retryMs = Math.Min(5000, Math.Max(500, (int)delta.TotalMilliseconds));
                    }
                    await Task.Delay(retryMs, shutdownToken).ConfigureAwait(false);
                    return true;
                }

                response.EnsureSuccessStatusCode();
                lock (_stateLock)
                {
                    _consecutiveFailures = 0;
                }
                return true;
            }
            catch (OperationCanceledException) when (shutdownToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                bool shouldWarn = false;
                lock (_stateLock)
                {
                    _consecutiveFailures++;
                    if (_consecutiveFailures >= ConsecutiveFailuresToPause)
                    {
                        _pausedUntilUtc = DateTime.UtcNow.AddSeconds(PauseDurationSeconds);
                        _consecutiveFailures = 0;
                        shouldWarn = !silentMode;
                    }
                }

                if (shouldWarn)
                {
                    string reason = ex is OperationCanceledException ? "Timed out" : ex.GetType().Name;
                    _logger.LogWarning("Discord webhook unreachable/blocked ({Reason}); pausing delivery for {Seconds}s.", reason, PauseDurationSeconds);
                }

                return false;
            }
        }

        private static string BuildEmbedJson(WebhookLogEntry entry)
        {
            var sb = new StringBuilder(512);
            sb.Append("{\"username\":\"PlayerFrisk\",\"embeds\":[{")
              .Append("\"title\":").Append(QuoteJson(Truncate(entry.Title, 256))).Append(',')
              .Append("\"color\":").Append(entry.Color).Append(',')
              .Append("\"fields\":[")
              .Append("{\"name\":").Append(QuoteJson(Truncate(entry.ActorLabel, 256))).Append(",\"value\":").Append(QuoteJson(Truncate(entry.ActorText, 1024))).Append(",\"inline\":true},")
              .Append("{\"name\":\"Target\",\"value\":").Append(QuoteJson(Truncate(entry.TargetText, 1024))).Append(",\"inline\":true},")
              .Append("{\"name\":\"Mode\",\"value\":").Append(QuoteJson(Truncate(entry.Mode, 256))).Append(",\"inline\":true}");

            if (!string.IsNullOrEmpty(entry.ItemText))
            {
                sb.Append(",{\"name\":\"Item\",\"value\":").Append(QuoteJson(Truncate(entry.ItemText!, 1024))).Append(",\"inline\":false}");
            }

            if (!string.IsNullOrEmpty(entry.DetailLabel) && !string.IsNullOrEmpty(entry.DetailText))
            {
                sb.Append(",{\"name\":").Append(QuoteJson(Truncate(entry.DetailLabel!, 256))).Append(",\"value\":").Append(QuoteJson(Truncate(entry.DetailText!, 1024))).Append(",\"inline\":false}");
            }

            sb.Append("],\"timestamp\":").Append(QuoteJson(entry.TimestampUtc.ToString("o"))).Append("}]}");
            return sb.ToString();
        }

        private static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= max)
            {
                return value ?? string.Empty;
            }
            return max <= 3 ? value.Substring(0, max) : value.Substring(0, max - 3) + "...";
        }

        private static string QuoteJson(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "\"\"";
            }

            var sb = new StringBuilder(value.Length + 8);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ')
                        {
                            sb.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            sb.Append(c);
                        }
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }
    }
}
