using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Threading.Tasks;
using Sabizan.Core;

namespace Sabizan.Network
{
    public sealed class GameClient : IDisposable
    {
        readonly TcpClient socket = new TcpClient();
        readonly string name, sessionId;
        readonly Task connectTask;
        readonly Stopwatch clock = Stopwatch.StartNew();
        Connection connection;
        bool disposed;
        double lastSnapshot;
        public Snapshot Latest { get; private set; }
        public string Error { get; private set; } = "";
        public bool Connected => connection != null && !connection.Closed && Error.Length == 0;
        public GameClient(string host, int port, string name, string sessionId = null)
        {
            this.name = name;
            this.sessionId = GameSimulation.CleanSessionId(sessionId);
            if (this.sessionId.Length == 0) this.sessionId = Guid.NewGuid().ToString("N");
            connectTask = socket.ConnectAsync(host, port);
        }
        public Snapshot Poll()
        {
            if (disposed) return null;
            if (connection == null)
            {
                if (connectTask.IsFaulted) { Error = connectTask.Exception?.GetBaseException().Message ?? "Connection failed"; return null; }
                if (!connectTask.IsCompleted)
                { if (clock.Elapsed.TotalSeconds > 5) { Error = "Connection timed out"; socket.Close(); } return null; }
                connection = new Connection(socket); connection.Send(Wire.Hello(name, sessionId)); lastSnapshot = clock.Elapsed.TotalSeconds;
            }
            Snapshot newest = null;
            try
            {
                while (connection.TryRead(out var bytes))
                using (var r = Wire.Read(bytes))
                {
                    var message = (Message)r.ReadByte();
                    if (message == Message.Snapshot) { newest = Wire.ReadSnapshot(r); Latest = newest; lastSnapshot = clock.Elapsed.TotalSeconds; }
                    else if (message == Message.Reject) Error = r.ReadString();
                    else if (message == Message.Ping) { int token = r.ReadInt32(); connection.Send(Wire.Pack(Message.Pong, w => w.Write(token))); }
                    else throw new InvalidDataException("Invalid server message");
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is FormatException) { Error = "Protocol error: " + ex.Message; }
            if (Error.Length == 0 && connection.Closed) Error = "Disconnected: " + connection.Error;
            if (Error.Length == 0 && clock.Elapsed.TotalSeconds - lastSnapshot > 5) Error = "Server timed out";
            return newest;
        }
        public void Send(PlayerInput input) { if (!disposed && Connected) connection.Send(Wire.Input(input)); }
        public void Logout() { if (Connected) connection.Send(Wire.Pack(Message.Logout)); }
        public void Dispose()
        {
            disposed = true; connection?.Dispose(); socket.Close();
            // Observe a connect failure even if the user cancelled the connection attempt.
            if (connectTask.IsFaulted) _ = connectTask.Exception;
        }
    }
}
