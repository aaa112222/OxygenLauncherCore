using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace Oxygen
{
    /// <summary>服务端限流（HTTP 429）异常，携带建议等待时间。</summary>
    public class RateLimitException : IOException
    {
        public TimeSpan RetryAfter { get; }
        public RateLimitException(string message, TimeSpan retryAfter) : base(message)
        {
            RetryAfter = retryAfter;
        }
    }

    /// <summary>带镜像重写、哈希校验、断点续传、重试与多线程分块并发的下载器。</summary>
    public class Downloader
    {
        private readonly HttpClient _http;
        private readonly Mirror _mirror;
        public int MaxRetries { get; set; }

        /// <summary>同时下载的文件数量上限（库/资源等批量下载）。</summary>
        public int MaxParallelFiles { get; set; } = 6;

        /// <summary>单个文件的最大并发连接数（HTTP Range 分块）。</summary>
        public int MaxConnectionsPerFile { get; set; } = 4;

        /// <summary>启用多线程分块下载的最小文件体积（字节）。小于此值走单流下载。</summary>
        public long ChunkThresholdBytes { get; set; } = 2L * 1024 * 1024;

        /// <summary>单个分块的最小体积（字节），用于限制分块数量。</summary>
        public long MinChunkBytes { get; set; } = 512L * 1024;

        private readonly object _cooldownGate = new object();
        private long _cooldownUntilTicks;
        private int _rateLimitRetries;

        /// <summary>限流退避的最大重试次数。</summary>
        public int MaxRateLimitRetries { get; set; } = 8;

        /// <summary>读取数据时的停顿超时（秒）：超过该时间未收到任何字节即视为连接挂死并重试，0 表示不限制。</summary>
        public int StallTimeoutSeconds { get; set; } = 30;

        /// <summary>分块下载时的整体进度回调（已完成字节数 / 总字节数），可为 null。</summary>
        public IProgress<KeyValuePair<long, long>> Progress { get; set; }

        /// <summary>当前生效的代理设置（供诊断与展示）。</summary>
        public ProxySettings Proxy { get; private set; }

        public Downloader(Mirror mirror, int maxRetries = 3, ProxySettings proxy = null)
        {
            _mirror = mirror ?? Mirror.Official();
            MaxRetries = maxRetries;
            Proxy = proxy ?? ProxySettings.System();
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = 64;

            _http = new HttpClient(Proxy.CreateHandler(32));
            _http.Timeout = TimeSpan.FromMinutes(2);
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("OxygenLauncher/2.0.0");
        }

        public string Rewrite(string url)
        {
            return _mirror.Rewrite(url);
        }

        public async Task<string> GetStringAsync(string url, CancellationToken ct = default(CancellationToken))
        {
            var real = _mirror.Rewrite(url);
            using (var resp = await _http.GetAsync(real, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            }
        }

        public async Task<string> GetStringAsync(string url, Dictionary<string, string> headers, CancellationToken ct = default(CancellationToken))
        {
            var real = _mirror.Rewrite(url);
            using (var req = new HttpRequestMessage(HttpMethod.Get, real))
            {
                if (headers != null)
                    foreach (var kv in headers)
                        req.Headers.TryAddWithoutValidation(kv.Key, kv.Value);
                using (var resp = await _http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    resp.EnsureSuccessStatusCode();
                    return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
        }

        public async Task<byte[]> GetBytesAsync(string url, CancellationToken ct = default(CancellationToken))
        {
            var real = _mirror.Rewrite(url);
            using (var resp = await _http.GetAsync(real, ct).ConfigureAwait(false))
            {
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }

        public async Task DownloadAsync(string url, string destPath, string sha1, CancellationToken ct = default(CancellationToken))
        {
            Util.EnsureDirectory(Path.GetDirectoryName(Path.GetFullPath(destPath)));

            // 已存在则跳过（有哈希则校验，无哈希且非空则直接跳过）
            if (File.Exists(destPath))
            {
                if (!string.IsNullOrEmpty(sha1))
                {
                    try
                    {
                        if (string.Equals(Util.ComputeSha1(destPath), sha1, StringComparison.OrdinalIgnoreCase)) return;
                    }
                    catch { /* 重新下载 */ }
                }
                else if (new FileInfo(destPath).Length > 0)
                {
                    return;
                }
            }

            var real = _mirror.Rewrite(url);
            var candidates = new List<string> { real };
            if (!string.Equals(real, url, StringComparison.OrdinalIgnoreCase))
                candidates.Add(url);

            var tmp = destPath + ".part";
            Exception lastError = null;

            foreach (var candidate in candidates)
            {
                for (int i = 0; i < MaxRetries; i++)
                {
                    try
                    {
                        await DownloadCoreAsync(candidate, tmp, ct).ConfigureAwait(false);
                        if (!string.IsNullOrEmpty(sha1))
                        {
                            var actual = Util.ComputeSha1(tmp);
                            if (!string.Equals(actual, sha1, StringComparison.OrdinalIgnoreCase))
                            {
                                // 校验失败说明已下载的数据不可信，清空后重新下载
                                CleanupPart(tmp);
                                throw new IOException($"SHA1 mismatch for {Path.GetFileName(destPath)}: expected {sha1}, got {actual}");
                            }
                        }
                        if (File.Exists(destPath)) File.Delete(destPath);
                        File.Move(tmp, destPath);
                        return;
                    }
                    catch (RateLimitException ex)
                    {
                        // 保留已下载的部分，限流恢复后继续续传
                        lastError = ex;
                        if (++_rateLimitRetries > MaxRateLimitRetries)
                            throw new IOException("服务端持续限流，已放弃: " + Path.GetFileName(destPath), ex);
                        await Task.Delay(ex.RetryAfter, ct).ConfigureAwait(false);
                        i--;
                    }
                    catch (Exception ex)
                    {
                        // 保留 .part 与分块状态，下次（含下次启动）从断点继续
                        lastError = ex;
                        if (i < MaxRetries - 1)
                            await Task.Delay(500 * (i + 1), ct).ConfigureAwait(false);
                    }
                }
            }
            throw new IOException($"Download failed: {url}\n{lastError?.Message}", lastError);
        }

        /// <summary>清理未完成的临时文件与分块状态。</summary>
        private static void CleanupPart(string tmpPath)
        {
            try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
            try { if (File.Exists(tmpPath + ".partstate")) File.Delete(tmpPath + ".partstate"); } catch { }
        }

        /// <summary>下载核心：先探测服务端是否支持 Range，支持则分块并发，否则单流下载。</summary>
        private async Task DownloadCoreAsync(string url, string destPath, CancellationToken ct)
        {
            long total = -1;
            bool rangeOk = false;
            try
            {
                var probe = await ProbeRangeAsync(url, ct).ConfigureAwait(false);
                total = probe.Item1;
                rangeOk = probe.Item2;
            }
            catch (RateLimitException)
            {
                throw;
            }
            catch
            {
                rangeOk = false;
            }

            if (rangeOk && total >= ChunkThresholdBytes && MaxConnectionsPerFile > 1)
            {
                try
                {
                    await DownloadParallelAsync(url, destPath, total, ct).ConfigureAwait(false);
                    return;
                }
                catch (RateLimitException)
                {
                    throw;
                }
                catch
                {
                    // 一块都没完成（镜像不支持 Range 或连接被重置）→ 清空后回退单流；
                    // 已有完成的块则保留，交给上层重试续传。
                    if (HasChunkProgress(destPath)) throw;
                    CleanupPart(destPath);
                }
            }

            // 单流下载；已有 .part 时从断点续传
            long resumeFrom = 0;
            if (rangeOk && File.Exists(destPath))
            {
                try { resumeFrom = new FileInfo(destPath).Length; } catch { resumeFrom = 0; }
                if (total > 0 && resumeFrom >= total) return;
            }
            await DownloadSingleAsync(url, destPath, ct, resumeFrom).ConfigureAwait(false);
        }

        /// <summary>分块状态文件是否存在且有已完成的块。</summary>
        private static bool HasChunkProgress(string destPath)
        {
            var state = destPath + ".partstate";
            try
            {
                if (!File.Exists(state)) return false;
                var lines = File.ReadAllLines(state);
                return lines.Length > 1 && lines[1].Trim().Length > 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>以 Range: bytes=0-0 探测资源总长度与是否支持分块（返回 total, supportRange）。</summary>
        private async Task<Tuple<long, bool>> ProbeRangeAsync(string url, CancellationToken ct)
        {
            await WaitCooldownAsync(ct).ConfigureAwait(false);
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Range = new RangeHeaderValue(0, 0);
                using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    ThrowIfRateLimited(resp);
                    if ((int)resp.StatusCode == 206)
                    {
                        var range = resp.Content.Headers.ContentRange;
                        if (range != null && range.HasLength)
                            return Tuple.Create(range.Length.Value, true);
                        return Tuple.Create(-1L, false);
                    }
                    if (resp.IsSuccessStatusCode)
                    {
                        var len = resp.Content.Headers.ContentLength;
                        return Tuple.Create(len ?? -1L, false);
                    }
                    return Tuple.Create(-1L, false);
                }
            }
        }

        /// <summary>分块并发下载到同一临时文件的不同偏移处；已完成的块记录在 .partstate 中，中断后可续传。</summary>
        private async Task DownloadParallelAsync(string url, string destPath, long total, CancellationToken ct)
        {
            int chunks = (int)Math.Min(MaxConnectionsPerFile, Math.Max(1, total / MinChunkBytes));
            if (chunks <= 1)
            {
                long resumeFrom = 0;
                if (File.Exists(destPath))
                {
                    try { resumeFrom = new FileInfo(destPath).Length; } catch { resumeFrom = 0; }
                    if (resumeFrom >= total) return;
                }
                await DownloadSingleAsync(url, destPath, ct, resumeFrom).ConfigureAwait(false);
                return;
            }

            var statePath = destPath + ".partstate";
            var completed = LoadChunkState(statePath, total, chunks);

            using (var fs = new FileStream(destPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.ReadWrite))
            {
                if (fs.Length != total) fs.SetLength(total);
            }
            if (completed == null)
            {
                completed = new HashSet<int>();
                SaveChunkState(statePath, total, chunks, completed);
            }

            var chunkSize = total / chunks;
            long reported = 0;
            var gate = new object();
            Exception failure = null;
            int rateLimited = 0;

            var tasks = new List<Task>();
            for (int i = 0; i < chunks; i++)
            {
                if (completed.Contains(i)) continue;
                int index = i;
                long from = i * chunkSize;
                long to = (i == chunks - 1) ? total - 1 : (from + chunkSize - 1);
                tasks.Add(Task.Run(async () =>
                {
                    try
                    {
                        long got = await DownloadChunkWithRetryAsync(url, destPath, from, to, ct, () => Interlocked.Increment(ref rateLimited)).ConfigureAwait(false);
                        lock (gate)
                        {
                            completed.Add(index);
                            SaveChunkState(statePath, total, chunks, completed);
                            reported += got;
                            Progress?.Report(new KeyValuePair<long, long>(reported, total));
                        }
                    }
                    catch (Exception ex)
                    {
                        lock (gate) failure = failure ?? ex;
                        throw;
                    }
                }, ct));
            }

            if (tasks.Count == 0) return;

            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (Exception)
            {
                throw failure ?? new IOException("分块下载失败");
            }

            if (failure != null) throw failure;

            var len = new FileInfo(destPath).Length;
            if (len != total)
                throw new IOException($"分块下载长度不匹配: 期望 {total}, 实际 {len}");

            try { File.Delete(statePath); } catch { }
        }

        /// <summary>读取分块完成状态；与当前总长度/分块数不匹配时返回 null（视为需要重新开始）。</summary>
        private static HashSet<int> LoadChunkState(string statePath, long total, int chunks)
        {
            try
            {
                if (!File.Exists(statePath)) return null;
                var lines = File.ReadAllLines(statePath);
                if (lines.Length < 2) return null;
                var header = lines[0].Split('|');
                if (header.Length < 3) return null;
                long savedTotal;
                int savedChunks;
                if (!long.TryParse(header[1], out savedTotal) || savedTotal != total) return null;
                if (!int.TryParse(header[2], out savedChunks) || savedChunks != chunks) return null;

                var set = new HashSet<int>();
                foreach (var part in lines[1].Split(','))
                {
                    int idx;
                    if (int.TryParse(part, out idx) && idx >= 0 && idx < chunks) set.Add(idx);
                }
                return set;
            }
            catch
            {
                return null;
            }
        }

        private static void SaveChunkState(string statePath, long total, int chunks, HashSet<int> completed)
        {
            try
            {
                var list = string.Join(",", completed.OrderBy(i => i));
                File.WriteAllText(statePath, "oxygen-part|" + total + "|" + chunks + Environment.NewLine + list);
            }
            catch { /* 状态写不进去只影响续传，不影响本次下载 */ }
        }

        private async Task<long> DownloadChunkWithRetryAsync(string url, string destPath, long from, long to, CancellationToken ct, Action onRateLimit)
        {
            Exception last = null;
            int attempts = MaxRetries;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    return await DownloadChunkAsync(url, destPath, from, to, ct).ConfigureAwait(false);
                }
                catch (RateLimitException ex)
                {
                    last = ex;
                    onRateLimit?.Invoke();
                    if (++_rateLimitRetries > MaxRateLimitRetries)
                        throw new IOException("服务端持续限流，已放弃分块下载", ex);
                    // 限流时整体退避，且不消耗重试次数
                    await Task.Delay(ex.RetryAfter, ct).ConfigureAwait(false);
                    i--;
                }
                catch (Exception ex)
                {
                    last = ex;
                    if (i < attempts - 1)
                        await Task.Delay(300 * (i + 1), ct).ConfigureAwait(false);
                }
            }
            throw last ?? new IOException("分块下载失败");
        }

        private async Task<long> DownloadChunkAsync(string url, string destPath, long from, long to, CancellationToken ct)
        {
            await WaitCooldownAsync(ct).ConfigureAwait(false);
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                req.Headers.Range = new RangeHeaderValue(from, to);
                using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    ThrowIfRateLimited(resp);
                    if ((int)resp.StatusCode != 206)
                        throw new IOException("服务端未返回 206 Partial Content (" + (int)resp.StatusCode + ")");

                    using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = new FileStream(destPath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                    {
                        dst.Position = from;
                        var buf = new byte[81920];
                        long got = 0;
                        int n;
                        while ((n = await ReadWithStallTimeoutAsync(src, buf, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            got += n;
                        }
                        if (got < to - from + 1)
                            throw new IOException("分块数据不完整: 期望 " + (to - from + 1) + ", 实际 " + got);
                    }
                }
            }
            return to - from + 1;
        }

        private async Task DownloadSingleAsync(string url, string destPath, CancellationToken ct, long resumeFrom = 0)
        {
            await WaitCooldownAsync(ct).ConfigureAwait(false);
            using (var req = new HttpRequestMessage(HttpMethod.Get, url))
            {
                if (resumeFrom > 0) req.Headers.Range = new RangeHeaderValue(resumeFrom, null);
                using (var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
                {
                    ThrowIfRateLimited(resp);
                    resp.EnsureSuccessStatusCode();

                    // 服务端忽略 Range 返回 200 → 只能从头下载
                    bool append = resumeFrom > 0 && (int)resp.StatusCode == 206;
                    long total = resp.Content.Headers.ContentLength ?? -1L;
                    if (append && resp.Content.Headers.ContentRange != null && resp.Content.Headers.ContentRange.HasLength)
                        total = resp.Content.Headers.ContentRange.Length.Value;

                    using (var src = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var dst = new FileStream(destPath, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        var buf = new byte[81920];
                        long done = append ? resumeFrom : 0;
                        int n;
                        while ((n = await ReadWithStallTimeoutAsync(src, buf, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            done += n;
                            if (total > 0) Progress?.Report(new KeyValuePair<long, long>(done, total));
                        }
                    }
                }
            }
        }

        /// <summary>带停顿超时的读取：长时间收不到字节就放弃当前连接并交由上层重试。</summary>
        private async Task<int> ReadWithStallTimeoutAsync(Stream src, byte[] buf, int count, CancellationToken ct)
        {
            if (StallTimeoutSeconds <= 0)
                return await src.ReadAsync(buf, 0, count, ct).ConfigureAwait(false);
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(TimeSpan.FromSeconds(StallTimeoutSeconds));
                try
                {
                    return await src.ReadAsync(buf, 0, count, cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new IOException("连接停顿超过 " + StallTimeoutSeconds + " 秒，放弃本次连接");
                }
            }
        }

        /// <summary>所有请求共享的限流冷却：一旦触发 429，全部下载短暂暂停。</summary>
        private async Task WaitCooldownAsync(CancellationToken ct)
        {
            while (true)
            {
                long until;
                lock (_cooldownGate) until = _cooldownUntilTicks;
                var now = DateTime.UtcNow.Ticks;
                if (until <= now) return;
                var ms = (until - now) / TimeSpan.TicksPerMillisecond;
                await Task.Delay((int)Math.Min(ms, 2000), ct).ConfigureAwait(false);
            }
        }

        /// <summary>429/503 转成带等待时间的限流异常，供上层退避重试。</summary>
        private void ThrowIfRateLimited(HttpResponseMessage resp)
        {
            var code = (int)resp.StatusCode;
            if (code == 429 || code == 503)
            {
                var retryAfter = resp.Headers.RetryAfter;
                TimeSpan wait;
                if (retryAfter != null && retryAfter.Delta.HasValue) wait = retryAfter.Delta.Value;
                else if (retryAfter != null && retryAfter.Date.HasValue)
                    wait = retryAfter.Date.Value - DateTimeOffset.UtcNow;
                else wait = TimeSpan.FromSeconds(3);
                if (wait < TimeSpan.FromMilliseconds(300)) wait = TimeSpan.FromMilliseconds(300);
                if (wait > TimeSpan.FromSeconds(60)) wait = TimeSpan.FromSeconds(60);
                lock (_cooldownGate)
                {
                    var until = DateTime.UtcNow.Add(wait).Ticks;
                    if (until > _cooldownUntilTicks) _cooldownUntilTicks = until;
                }
                throw new RateLimitException("服务端限流 (" + code + ")，等待 " + (int)wait.TotalSeconds + "s 后重试", wait);
            }
        }
    }
}