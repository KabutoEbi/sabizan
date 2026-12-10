using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using Sabizan.Core;

namespace Sabizan.Network
{
    public sealed class GameServer : IDisposable
    {
        sealed class Peer
        {
            public Connection Connection;
            public int Id, LastSequence, PingToken, RewindAllowance = 1;
            public double LastReceive, PingSent, RejectAt, ReturnToLobbyAt;
            public bool AwaitingPong;
            public Queue<PlayerInput> Pending = new Queue<PlayerInput>();
            public PlayerInput LastInput;
        }
        readonly TcpListener listener;
        readonly List<Peer> peers = new List<Peer>();
        readonly Stopwatch clock = Stopwatch.StartNew();
        public readonly GameSimulation Simulation;
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public Action<string> Log;
        public GameServer(int port = 7777, int seed = 0, bool loopbackOnly = false)
        {
            Simulation = new GameSimulation(seed == 0 ? Environment.TickCount : seed);
            listener = new TcpListener(loopbackOnly ? IPAddress.Loopback : IPAddress.Any, port);
            listener.Start(16);
        }
        public void Tick()
        {
            double now = clock.Elapsed.TotalSeconds;
            for (int accept = 0; accept < 16 && listener.Pending(); accept++)
            {
                var socket = listener.AcceptTcpClient();
                if (peers.Count >= 16) { socket.Close(); continue; }
                peers.Add(new Peer { Connection = new Connection(socket), LastReceive = now, PingSent = now });
            }
            var commands = new Dictionary<int, PlayerInput>();
            foreach (var peer in peers.ToArray())
            {
                try
                {
                    while (peer.RejectAt == 0 && peer.Connection.TryRead(out var bytes))
                    {
                        peer.LastReceive = now;
                        using (var r = Wire.Read(bytes))
                        {
                            var message = (Message)r.ReadByte();
                            if (peer.Id == 0)
                            {
                                if (message != Message.Hello) throw new InvalidDataException("Expected hello");
                                int version = r.ReadInt32(); string name = r.ReadString(); string sessionId = r.ReadString();
                                if (version != Rules.Protocol) { Reject(peer, "Version mismatch", now); continue; }
                                if (GameSimulation.CleanSessionId(sessionId) != sessionId) { Reject(peer, "Invalid player identity", now); continue; }
                                var player = Simulation.Join(name, sessionId);
                                if (player == null) { Reject(peer, "Server full or this player is already connected", now); continue; }
                                peer.Id = player.Id; Log?.Invoke($"JOIN {player.Id}: {player.Name}");
                            }
                            else if (message == Message.Input)
                            {
                                var input = Wire.ReadInput(r);
                                if (!input.IsValid || input.Sequence <= peer.LastSequence || peer.Pending.Count >= 8) throw new InvalidDataException("Invalid input or input flood");
                                input.ViewTick = Math.Max(Simulation.Tick - peer.RewindAllowance, Math.Min(Simulation.Tick, input.ViewTick));
                                peer.LastSequence = input.Sequence; peer.Pending.Enqueue(input);
                            }
                            else if (message == Message.Pong)
                            {
                                int token = r.ReadInt32();
                                if (peer.AwaitingPong && token == peer.PingToken)
                                {
                                    peer.AwaitingPong = false;
                                    peer.RewindAllowance = Math.Min(Rules.MaxRewindTicks, Math.Max(1, (int)Math.Ceiling((now - peer.PingSent) * Rules.TickRate / 2) + 1));
                                }
                            }
                            else if (message == Message.Logout) { peer.Connection.Dispose(); break; }
                            else throw new InvalidDataException("Unexpected message");
                            if (r.BaseStream.Position != r.BaseStream.Length) throw new InvalidDataException("Trailing bytes");
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is OverflowException || ex is FormatException)
                { Log?.Invoke("Protocol rejected: " + ex.Message); peer.Connection.Dispose(); }
                if (peer.Connection.Closed || now - peer.LastReceive > (peer.Id == 0 ? 3 : 5) ||
                    (peer.RejectAt > 0 && now >= peer.RejectAt) || (peer.ReturnToLobbyAt > 0 && now >= peer.ReturnToLobbyAt))
                {
                    Simulation.Disconnect(peer.Id); peer.Connection.Dispose(); peers.Remove(peer); Log?.Invoke($"LEAVE {peer.Id}"); continue;
                }
                if (peer.Id == 0) continue;
                if (peer.Pending.Count > 0) peer.LastInput = peer.Pending.Dequeue();
                else peer.LastInput = now - peer.LastReceive > .25 ? default : peer.LastInput.Continuous();
                commands[peer.Id] = peer.LastInput;
                if (!peer.AwaitingPong && now - peer.PingSent >= 1)
                {
                    peer.PingToken++; peer.PingSent = now; peer.AwaitingPong = true;
                    peer.Connection.Send(Wire.Pack(Message.Ping, w => w.Write(peer.PingToken)));
                }
            }
            Simulation.Step(commands);
            foreach (var peer in peers)
                if (peer.Id != 0 && !peer.Connection.Closed)
                {
                    peer.Connection.Send(Wire.Snapshot(Simulation.Capture(peer.Id, peer.LastInput.Sequence)));
                    var player = Simulation.Players.Find(p => p.Id == peer.Id);
                    if (player != null && player.Dead && peer.ReturnToLobbyAt == 0) peer.ReturnToLobbyAt = now + .25;
                }
        }
        static void Reject(Peer peer, string reason, double now)
        { peer.Connection.Send(Wire.Pack(Message.Reject, w => w.Write(reason))); peer.RejectAt = now + .25; }
        public void Dispose()
        {
            listener.Stop();
            foreach (var peer in peers) peer.Connection.Dispose();
            peers.Clear();
        }
    }
}
