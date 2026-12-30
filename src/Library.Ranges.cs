using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace DiscShelf;

public sealed partial class Library
{
    // Keep the original response for the first piece. If any extra request
    // fails validation, use that untouched response for the whole ISO.
    async Task<bool> TryDownloadRanges(HttpResponseMessage first, FileStream output,
        IProgress<Meter> progress, CancellationToken ct)
    {
        const int parts = Web.DownloadConnections;
        var headers = first.Content.Headers;
        if (headers.ContentLength is not long size || size < 32L * 1024 * 1024 ||
            !first.Headers.AcceptRanges.Contains("bytes", StringComparer.OrdinalIgnoreCase) ||
            headers.ContentEncoding.Count != 0 || first.Headers.ETag is not { IsWeak: false, Tag: not "*" } tag)
            return false;

        var uri = first.RequestMessage!.RequestUri!;
        var responses = new HttpResponseMessage[parts];
        responses[0] = first;
        long Start(int i) => size * i / parts;
        async Task<bool> Open(int i, CancellationToken token)
        {
            long start = Start(i), end = Start(i + 1) - 1;
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(start, end);
            request.Headers.IfRange = new RangeConditionHeaderValue(tag);
            request.Headers.AcceptEncoding.ParseAdd("identity");
            var reply = responses[i] = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            var h = reply.Content.Headers;
            return reply.StatusCode == HttpStatusCode.PartialContent && reply.RequestMessage?.RequestUri == uri &&
                tag.Equals(reply.Headers.ETag) && h.ContentEncoding.Count == 0 && h.ContentLength == end - start + 1 &&
                h.ContentRange is { Unit: "bytes" } range && range.From == start && range.To == end && range.Length == size &&
                h.ContentType?.MediaType?.StartsWith("text/", StringComparison.OrdinalIgnoreCase) != true;
        }

        try
        {
            await Pause.WaitAsync(ct);
            using (var probe = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                probe.CancelAfter(TimeSpan.FromSeconds(15));
                try
                {
                    var replies = await Task.WhenAll(Enumerable.Range(1, parts - 1).Select(i => Open(i, probe.Token)));
                    if (!replies.All(ok => ok)) return false;
                }
                catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or IOException or OperationCanceledException)
                { return false; }
            }

            await Pause.WaitAsync(ct);
            output.SetLength(size);
            var handle = output.SafeFileHandle;
            var timer = Stopwatch.StartNew();
            long total = 0, last = 0;
            const string stage = "Downloading to PC";
            progress.Report(new(stage, 0, size, 0));
            async ValueTask Wait(CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (!Pause.Paused) return;
                lock (timer) timer.Stop();
                await Pause.WaitAsync(token);
                lock (timer) timer.Start();
            }

            var options = new ParallelOptions { MaxDegreeOfParallelism = parts, CancellationToken = ct };
            await Parallel.ForEachAsync(Enumerable.Range(0, parts), options, async (i, token) =>
            {
                await using var stream = await responses[i].Content.ReadAsStreamAsync(token);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                byte[] buffer = new byte[512 * 1024];
                long end = Start(i + 1);
                for (long offset = Start(i); offset < end;)
                {
                    await Wait(token);
                    var chunk = buffer.AsMemory(0, (int)Math.Min(buffer.Length, end - offset));
                    timeout.CancelAfter(TimeSpan.FromSeconds(75));
                    await stream.ReadExactlyAsync(chunk, timeout.Token);
                    timeout.CancelAfter(Timeout.InfiniteTimeSpan);
                    await Wait(token);
                    await RandomAccess.WriteAsync(handle, chunk, offset, token);
                    offset += chunk.Length;
                    lock (timer)
                    {
                        total += chunk.Length;
                        if (timer.ElapsedMilliseconds - last >= 160)
                        {
                            last = timer.ElapsedMilliseconds;
                            progress.Report(new(stage, total, size, total / timer.Elapsed.TotalSeconds));
                        }
                    }
                }
            });
            if (total != size) throw new InvalidDataException("Incomplete download. No library image was changed.");
            progress.Report(new(stage, total, size, 0));
            return true;
        }
        finally
        {
            for (int i = 1; i < parts; i++) responses[i]?.Dispose();
        }
    }
}
