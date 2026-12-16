using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using SaltCoop.Core.Protocol;
using SaltCoop.Core.Session;
using SaltCoop.Core.Sync;
using SaltCoop.Core.Transport;

namespace SaltCoop.FakeClient
{
    /// <summary>
    /// Headless player for tests: joins or hosts a session without the game, walks a scripted path, and prints a one-line
    /// JSON summary. Its path is relative to the host's first reported position, so it appears near the host in game.
    /// </summary>
    internal static class Program
    {
        private const double SendRate = 30;

        private sealed class Options
        {
            public bool Host;
            public string Join;
            public int Port = 27500;
            public string Script = "circle";
            public double Duration = 10;
            public string Name = "fake";
            public string Password = "";
            public string Fingerprint = "game";
            public string ModVersion = SaltCoop.Core.Session.SessionConfig.CurrentVersion;
            public double DelayMs, JitterMs, Loss;
            public float GotoX, GotoY;
        }

        private static int Main(string[] args)
        {
            Options options;
            try { options = Parse(args); }
            catch (ArgumentException e)
            {
                Console.Error.WriteLine(e.Message);
                return 2;
            }
            return new Runner(options).Run();
        }

        private static Options Parse(string[] args)
        {
            var o = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--host": o.Host = true; break;
                    case "--join": o.Join = Next(args, ref i); break;
                    case "--port": o.Port = int.Parse(Next(args, ref i), CultureInfo.InvariantCulture); break;
                    case "--script": o.Script = Next(args, ref i); break;
                    case "--duration": o.Duration = Num(args, ref i); break;
                    case "--name": o.Name = Next(args, ref i); break;
                    case "--password": o.Password = Next(args, ref i); break;
                    case "--game-fingerprint": o.Fingerprint = Next(args, ref i); break;
                    case "--mod-version": o.ModVersion = Next(args, ref i); break;
                    case "--delay-ms": o.DelayMs = Num(args, ref i); break;
                    case "--jitter-ms": o.JitterMs = Num(args, ref i); break;
                    case "--loss": o.Loss = Num(args, ref i); break;
                    case "--x": o.GotoX = (float)Num(args, ref i); break;
                    case "--y": o.GotoY = (float)Num(args, ref i); break;
                    default: throw new ArgumentException("未知参数：" + args[i]);
                }
            }
            if (o.Host == (o.Join != null)) throw new ArgumentException("必须且只能指定 --host 或 --join <地址>");
            return o;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length) throw new ArgumentException("参数缺少取值：" + args[i]);
            return args[++i];
        }

        private static double Num(string[] args, ref int i) => double.Parse(Next(args, ref i), CultureInfo.InvariantCulture);

        private sealed class Runner
        {
            private readonly Options _o;
            private readonly Dictionary<byte, int> _received = new Dictionary<byte, int>();
            private readonly Dictionary<byte, double> _lastAt = new Dictionary<byte, double>();
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private double _maxGap;
            private bool _hasOrigin;
            private float _originX, _originY;
            private int _sent;
            private uint _sequence;
            private string _rejected;
            private bool _hostLost;
            private int _monsterPackets;
            private long _monsterBytes;
            private double _firstMonsterAt = -1, _lastMonsterAt;
            private readonly HashSet<ushort> _monsterIds = new HashSet<ushort>();
            private readonly List<string> _gone = new List<string>();

            public Runner(Options o) { _o = o; }

            public int Run()
            {
                ITransport transport;
                try { transport = Connect(); }
                catch (TransportException e)
                {
                    Console.Error.WriteLine(e.Message);
                    return 3;
                }

                if (_o.DelayMs > 0 || _o.JitterMs > 0 || _o.Loss > 0)
                    transport = new ImpairedTransport(transport, _o.DelayMs, _o.JitterMs, _o.Loss, Environment.TickCount);

                using (transport)
                {
                    var config = new SessionConfig { Name = _o.Name, Password = _o.Password, GameFingerprint = _o.Fingerprint, ModVersion = _o.ModVersion, TestMode = true };
                    return _o.Host ? RunHost(transport, config) : RunClient(transport, config);
                }
            }

            private ITransport Connect()
            {
                if (_o.Host) return LoopbackTransport.Listen(_o.Port);
                var parts = _o.Join.Split(':');
                var deadline = Stopwatch.StartNew();
                while (true)
                {
                    try { return LoopbackTransport.Connect(parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture)); }
                    catch (TransportException) when (deadline.Elapsed.TotalSeconds < 5) { Thread.Sleep(100); }
                }
            }

            private int RunHost(ITransport transport, SessionConfig config)
            {
                var session = new HostSession(transport, config, () => true);
                session.StateReceived += OnState;
                Loop(session.Tick, () => (byte?)0, session.SendLocalState);
                session.Leave();
                transport.Tick(_clock.Elapsed.TotalSeconds + 1);
                Summary(0);
                return 0;
            }

            private int RunClient(ITransport transport, SessionConfig config)
            {
                var session = new ClientSession(transport, config);
                session.StateReceived += OnState;
                session.Rejected += r => _rejected = r.ToString();
                session.HostLost += () => _hostLost = true;
                session.MonstersReceived += OnMonsters;
                session.MonsterGoneReceived += g => _gone.Add("{\"id\":" + g.NetId + ",\"reason\":\"" + g.Reason + "\"}");
                session.Start();
                Loop(session.Tick, () => session.LocalPlayerId, session.SendLocalState);
                var playerId = session.LocalPlayerId;
                session.Leave();
                transport.Tick(_clock.Elapsed.TotalSeconds + 1);
                Summary(playerId);
                return 0;
            }

            private void Loop(Action<double> tick, Func<byte?> localId, Action<PlayerState> send)
            {
                var pacer = new SendPacer(SendRate);
                while (true)
                {
                    var now = _clock.Elapsed.TotalSeconds;
                    if (now >= _o.Duration || _rejected != null || _hostLost) return;
                    tick(now);
                    var id = localId();
                    if (id != null && pacer.IsDue(now))
                    {
                        send(Scripted(id.Value, now));
                        _sent++;
                    }
                    Thread.Sleep(5);
                }
            }

            private PlayerState Scripted(byte id, double now)
            {
                float dx, dy = 0;
                var progress = now / _o.Duration;
                switch (_o.Script)
                {
                    case "far":
                        dx = progress > 0.2 && progress < 0.6 ? 20000f : 150f;
                        break;
                    case "idle":
                        dx = 150f;
                        break;
                    case "follow":
                        // Beside the host, --x pixels to the side (150 by default).
                        dx = _o.GotoX != 0 ? _o.GotoX : 150f;
                        break;
                    case "goto":
                        // Stand at (--x, --y) for the first 70% of the run, then come back next to the host.
                        if (progress < 0.7)
                            return new PlayerState(id, ++_sequence, _o.GotoX, _o.GotoY, 0, 0, 1, 0, "idle", 0, 0, 100);
                        dx = 150f;
                        break;
                    default:
                        dx = (float)(200 * Math.Cos(now));
                        break;
                }
                var moving = _o.Script == "circle";
                return new PlayerState(id, ++_sequence, _originX + dx, _originY + dy, 0, 0, 1, 0, moving ? "run" : "idle", 0, 0, 100);
            }

            private void OnState(PlayerState s)
            {
                // "follow" stays beside the host wherever the host goes (a boss fight pulls the host into its arena).
                if (s.PlayerId == 0 && (!_hasOrigin || _o.Script == "follow"))
                {
                    _hasOrigin = true;
                    _originX = s.X;
                    _originY = s.Y;
                }

                var now = _clock.Elapsed.TotalSeconds;
                _received.TryGetValue(s.PlayerId, out var count);
                _received[s.PlayerId] = count + 1;
                if (_lastAt.TryGetValue(s.PlayerId, out var last)) _maxGap = Math.Max(_maxGap, now - last);
                _lastAt[s.PlayerId] = now;
            }

            private void OnMonsters(MonsterStates m)
            {
                var now = _clock.Elapsed.TotalSeconds;
                if (_firstMonsterAt < 0) _firstMonsterAt = now;
                _lastMonsterAt = now;
                _monsterPackets++;
                _monsterBytes += PacketCodec.Encode(m).Length;
                foreach (var s in m.Monsters) _monsterIds.Add(s.NetId);
            }

            private void Summary(byte? playerId)
            {
                var span = _lastMonsterAt - _firstMonsterAt;
                var monsterRate = span > 1 ? (int)(_monsterBytes / span) : 0;
                var received = string.Join(",", _received.OrderBy(kv => kv.Key).Select(kv => "\"" + kv.Key + "\":" + kv.Value));
                var rejected = _rejected == null ? "null" : "\"" + _rejected + "\"";
                Console.WriteLine("{\"joined\":" + (playerId.HasValue ? "true" : "false") + ",\"sent\":" + _sent + ",\"received\":{" + received + "},\"maxGapMs\":"
                    + (int)(_maxGap * 1000) + ",\"rejected\":" + rejected + ",\"hostLost\":" + (_hostLost ? "true" : "false")
                    + ",\"playerId\":" + (playerId?.ToString(CultureInfo.InvariantCulture) ?? "null")
                    + ",\"monsterPackets\":" + _monsterPackets + ",\"monsterBytesPerSec\":" + monsterRate
                    + ",\"monsterIds\":[" + string.Join(",", _monsterIds.OrderBy(i => i)) + "],\"gone\":[" + string.Join(",", _gone) + "]}");
            }
        }
    }
}
