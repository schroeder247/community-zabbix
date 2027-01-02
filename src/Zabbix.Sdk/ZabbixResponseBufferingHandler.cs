// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.
// SPDX-FileCopyrightText: 2026 Community Zabbix contributors
// SPDX-License-Identifier: MPL-2.0
using System.IO.Pipelines;

namespace Community.Zabbix;

/// <summary>
/// Reads the reply's body inside the deadline. The innermost handler of a client's pipeline, below the standard
/// resilience handler, it reads the whole body under the token that carries the per-attempt and total timeouts, so a
/// server that stalls mid-body fails the attempt as a <c>TimeoutRejectedException</c> and the read is retried, instead
/// of holding the caller for ever once the headers have arrived.
/// </summary>
/// <remarks>
/// The body is bounded by <see cref="ZabbixClientOptions.MaxResponseContentBytes"/>, and every instance shares a process-wide
/// budget for buffered response bytes. A reply that passes either bound fails as <see cref="InvalidDataException"/>, which
/// the standard retry does not handle, so an oversized read is not sent again.
/// The body is copied once into a <see cref="Pipe"/>'s pooled segments and handed on as a
/// <see cref="ZabbixBufferedContent"/> the transport reads in place. <c>HttpClient.Timeout</c> and
/// <c>HttpCompletionOption.ResponseContentRead</c> act outside the resilience handler, and
/// <see cref="HttpContent.LoadIntoBufferAsync(long, CancellationToken)"/> buffers into a growing array the transport
/// would copy a second time.
/// </remarks>
internal sealed class ZabbixResponseBufferingHandler(long maxBytes, ZabbixResponseBufferBudget? budget = null) : DelegatingHandler
{
    // The most one reply may hold: the bound, and no more than one buffer does.
    private readonly long _bound = Math.Min(maxBytes, int.MaxValue);
    private readonly ZabbixResponseBufferBudget _budget = budget ?? ZabbixResponseBufferBudget.Shared;

    // A backstop behind BudgetedWriteStream's pre-write admission: the body is wanted whole, and the reader below watches
    // it grow without consuming it. A compressed body can therefore never inflate unboundedly into the pipe.
    private readonly PipeOptions _upToTheBound = new(
        pauseWriterThreshold: Math.Min(maxBytes, int.MaxValue) + 1, resumeWriterThreshold: (Math.Min(maxBytes, int.MaxValue) + 1) / 2,
        minimumSegmentSize: 16 * 1024, useSynchronizationContext: false);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2025:Ensure tasks using IDisposable instances complete before the instances are disposed", Justification = "The copy is awaited on every path, the success and the catch, before the token source is disposed.")]
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        var pipe = new Pipe(_upToTheBound);
        ZabbixResponseBufferBudget.Reservation? reservation = _budget.CreateReservation(_bound);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task copying = Task.CompletedTask;
        try
        {
            long bound = _bound;
            if (response.Content.Headers.ContentLength is long declared && declared > bound) throw TooLarge(request, bound);

            // CopyToAsync hands the token to the content itself (a connection's body, or any HttpContent), where
            // ReadAsStreamAsync would buffer a content that is not a connection's first, without it; its failures are
            // the platform's HttpRequestException ("Error while copying content to a stream"), which the retry knows.
            HttpContent received = response.Content;
            copying = CopyAsync(received, pipe.Writer, reservation, request, stop.Token);
            ReadResult read;
            while (true)
            {
                // Nothing consumed, everything examined: the next read waits for more. The length check is a second bound
                // behind the stream that admits each write, and keeps this reader safe if its writer ever changes.
                read = await pipe.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
                if (read.Buffer.Length > bound) throw TooLarge(request, bound);
                if (read.IsCompleted) break;
                pipe.Reader.AdvanceTo(read.Buffer.Start, read.Buffer.End);
            }
            await copying.ConfigureAwait(false);
            response.Content = new ZabbixBufferedContent(pipe.Reader, read.Buffer, received.Headers, reservation);
            reservation = null;                         // the buffered content releases the budget with the pipe's segments
            received.Dispose();
            return response;
        }
        catch
        {
            try
            {
                await stop.CancelAsync().ConfigureAwait(false);
                await copying.ConfigureAwait(false);
                await pipe.Reader.CompleteAsync().ConfigureAwait(false);
            }
            finally
            {
                reservation?.Dispose();
                response.Dispose();
            }
            throw;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Not swallowed: the failure completes the pipe, and the reader's ReadAsync throws it.")]
    private static async Task CopyAsync(
        HttpContent content, PipeWriter writer, ZabbixResponseBufferBudget.Reservation reservation,
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            Stream target = new BudgetedWriteStream(writer.AsStream(leaveOpen: true), reservation, request);
            await using (target.ConfigureAwait(false)) await content.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            await writer.CompleteAsync().ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            await writer.CompleteAsync(failure).ConfigureAwait(false);
        }
    }

    private static InvalidDataException TooLarge(HttpRequestMessage request, long bound)
        => Refused(request, $"larger than MaxResponseContentBytes ({bound} bytes)");

    private static InvalidDataException BudgetExhausted(HttpRequestMessage request, long bound)
        => Refused(request, $"larger than the remaining process-wide response-buffer budget ({bound} bytes in all)");

    private static InvalidDataException Refused(HttpRequestMessage request, string reason)
    {
        string method = request.Options.TryGetValue(ZabbixHttp.Method, out ZabbixApiMethod name) ? name.Name : "the request";
        var tooLarge = new InvalidDataException(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"The reply to {method} is {reason}."));
        // The server sent a reply, which the caller's query made too wide: nothing the client's health check should fail on.
        ZabbixClientActivity.MarkAnswer(tooLarge);
        return tooLarge;
    }

    private sealed class BudgetedWriteStream(
        Stream target, ZabbixResponseBufferBudget.Reservation reservation, HttpRequestMessage request) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => target.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => target.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            Reserve(count);
            target.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Reserve(buffer.Length);
            target.Write(buffer);
        }

        public override void WriteByte(byte value)
        {
            Reserve(1);
            target.WriteByte(value);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Reserve(count);
            return target.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reserve(buffer.Length);
            return target.WriteAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) target.Dispose();
            base.Dispose(disposing);
        }

        private void Reserve(int bytes)
        {
            switch (reservation.TryAdd(bytes))
            {
                case ZabbixResponseBufferBudget.Admission.Accepted:
                    return;
                case ZabbixResponseBufferBudget.Admission.ResponseLimit:
                    throw TooLarge(request, reservation.Bound);
                default:
                    throw BudgetExhausted(request, reservation.Capacity);
            }
        }
    }
}

/// <summary>The byte budget shared by every response-buffering handler in this process.</summary>
internal sealed class ZabbixResponseBufferBudget
{
    private readonly long _capacity;
    private long _held;

    public ZabbixResponseBufferBudget(long capacity)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        _capacity = capacity;
    }

    public static ZabbixResponseBufferBudget Shared { get; } = new(ZabbixClientOptions.ResponseBufferCapacity);

    public Reservation CreateReservation(long bound) => new(this, bound);

    private bool TryAdd(int bytes)
    {
        long held;
        do
        {
            held = Volatile.Read(ref _held);
            if (bytes > _capacity - held) return false;
        }
        while (Interlocked.CompareExchange(ref _held, held + bytes, held) != held);
        return true;
    }

    private void Release(long bytes) => Interlocked.Add(ref _held, -bytes);

    internal enum Admission
    {
        Accepted,
        ResponseLimit,
        ProcessLimit,
    }

    internal sealed class Reservation(ZabbixResponseBufferBudget budget, long bound) : IDisposable
    {
        private long _held;

        public long Bound { get; } = bound;
        public long Capacity => budget._capacity;

        public Admission TryAdd(int bytes)
        {
            long held;
            do
            {
                held = Volatile.Read(ref _held);
                if (bytes > Bound - held) return Admission.ResponseLimit;
            }
            while (Interlocked.CompareExchange(ref _held, held + bytes, held) != held);

            if (budget.TryAdd(bytes)) return Admission.Accepted;
            Interlocked.Add(ref _held, -bytes);
            return Admission.ProcessLimit;
        }

        public void Dispose()
        {
            long held = Interlocked.Exchange(ref _held, 0);
            if (held > 0) budget.Release(held);
        }
    }
}
