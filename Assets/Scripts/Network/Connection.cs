using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Threading;

namespace Sabizan.Network
{
    // Socket IO never runs on Unity's main thread. Both queues are bounded.
    public sealed class Connection : IDisposable
    {
        readonly TcpClient socket;
        readonly ConcurrentQueue<byte[]> incoming = new ConcurrentQueue<byte[]>();
        readonly ConcurrentQueue<byte[]> outgoing = new ConcurrentQueue<byte[]>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        int closed, incomingCount, outgoingCount;
        public bool Closed => Volatile.Read(ref closed) != 0;
        public string Error { get; private set; } = "";
        public Connection(TcpClient socket)
        {
            this.socket = socket;
            socket.NoDelay = true; socket.SendTimeout = 2000;
            new Thread(Receive) { IsBackground = true, Name = "Sabizan receive" }.Start();
            new Thread(SendLoop) { IsBackground = true, Name = "Sabizan send" }.Start();
        }
        public bool TryRead(out byte[] bytes)
        {
            if (!incoming.TryDequeue(out bytes)) return false;
            Interlocked.Decrement(ref incomingCount); return true;
        }
        public void Send(byte[] bytes)
        {
            if (Closed) return;
            if (Interlocked.Increment(ref outgoingCount) > 64) { Fail("Send queue overflow"); return; }
            outgoing.Enqueue(bytes); signal.Set();
        }
        void Receive()
        {
            try
            {
                var stream = socket.GetStream(); var prefix = new byte[4];
                while (!Closed)
                {
                    Exact(stream, prefix);
                    int length = prefix[0] | prefix[1] << 8 | prefix[2] << 16 | prefix[3] << 24;
                    if (length < 1 || length > Wire.MaxFrame) throw new InvalidDataException("Invalid frame size");
                    var bytes = new byte[length]; Exact(stream, bytes);
                    if (Interlocked.Increment(ref incomingCount) > 64) throw new InvalidDataException("Receive queue overflow");
                    incoming.Enqueue(bytes);
                }
            }
            catch (Exception ex) { Fail(ex.Message); }
        }
        static void Exact(NetworkStream stream, byte[] bytes)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int count = stream.Read(bytes, offset, bytes.Length - offset);
                if (count == 0) throw new EndOfStreamException("Peer disconnected");
                offset += count;
            }
        }
        void SendLoop()
        {
            try
            {
                var stream = socket.GetStream();
                while (!Closed)
                {
                    if (!outgoing.TryDequeue(out var bytes)) { signal.WaitOne(100); continue; }
                    Interlocked.Decrement(ref outgoingCount);
                    int n = bytes.Length;
                    var prefix = new[] { (byte)n, (byte)(n >> 8), (byte)(n >> 16), (byte)(n >> 24) };
                    stream.Write(prefix, 0, 4); stream.Write(bytes, 0, n);
                }
            }
            catch (Exception ex) { Fail(ex.Message); }
        }
        void Fail(string reason) { Error = reason; Dispose(); }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            socket.Close(); signal.Set();
        }
    }
}
