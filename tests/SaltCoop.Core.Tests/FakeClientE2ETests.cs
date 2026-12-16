using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Xunit;

namespace SaltCoop.Core.Tests
{
    public class FakeClientE2ETests
    {
        private static string ExePath()
        {
            var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            // Directory.Build.props puts both projects in bin/<configuration>.
            var configuration = dir.Name;
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "SaltCoop.sln"))) dir = dir.Parent;
            return Path.Combine(dir.FullName, "tools", "SaltCoop.FakeClient", "bin", configuration, "SaltCoop.FakeClient.exe");
        }

        private static int FreePort()
        {
            var l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            var port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static Process Start(string args)
        {
            return Process.Start(new ProcessStartInfo(ExePath(), args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            });
        }

        private static string Finish(Process p)
        {
            var stdout = p.StandardOutput.ReadToEndAsync();
            var stderr = p.StandardError.ReadToEndAsync();
            Assert.True(p.WaitForExit(60000), "fake client did not exit");
            Assert.True(stderr.Wait(5000));
            Assert.True(stdout.Wait(5000));
            Assert.True(p.ExitCode == 0, "exit " + p.ExitCode + ": " + stderr.Result + stdout.Result);
            return stdout.Result;
        }

        private static int Received(string json, int player)
        {
            var m = Regex.Match(json, "\"" + player + "\":(\\d+)");
            return m.Success ? int.Parse(m.Groups[1].Value) : 0;
        }

        private static int MaxGap(string json) => int.Parse(Regex.Match(json, "\"maxGapMs\":(\\d+)").Groups[1].Value);

        private static int PlayerId(string json) => int.Parse(Regex.Match(json, "\"playerId\":(\\d+)").Groups[1].Value);

        [Fact]
        public void E2E_HostAndTwoFakeClients_ExchangeUnder150ms2PercentLoss()
        {
            const string impair = " --delay-ms 75 --jitter-ms 5 --loss 0.02 --duration 20 --script circle --password pw";
            var port = FreePort();
            var host = Start("--host --port " + port + " --name host" + impair);
            System.Threading.Thread.Sleep(300);
            var a = Start("--join 127.0.0.1:" + port + " --name a" + impair);
            var b = Start("--join 127.0.0.1:" + port + " --name b" + impair);

            var hostOut = Finish(host);
            var aOut = Finish(a);
            var bOut = Finish(b);

            Assert.Contains("\"joined\":true", aOut);
            Assert.Contains("\"joined\":true", bOut);
            // The host assigns ids in Hello arrival order. Either process may finish the handshake first.
            var aId = PlayerId(aOut);
            var bId = PlayerId(bOut);
            Assert.InRange(aId, 1, 2);
            Assert.InRange(bId, 1, 2);
            Assert.NotEqual(aId, bId);

            // 30 Hz for about 15 s of overlap is about 450 states; 2% loss per hop must still leave most of them.
            Assert.True(Received(hostOut, 1) > 300, hostOut);
            Assert.True(Received(hostOut, 2) > 300, hostOut);
            Assert.True(Received(aOut, 0) > 300, aOut);
            Assert.True(Received(aOut, bId) > 300, aOut);
            Assert.True(Received(bOut, 0) > 300, bOut);
            Assert.True(Received(bOut, aId) > 300, bOut);

            Assert.True(MaxGap(aOut) < 500, aOut);
            Assert.True(MaxGap(bOut) < 500, bOut);
        }

        [Fact]
        public void E2E_WrongPassword_ReportsRejectionAndExitsCleanly()
        {
            var port = FreePort();
            var host = Start("--host --port " + port + " --password pw --duration 4 --script idle");
            System.Threading.Thread.Sleep(300);
            var guest = Start("--join 127.0.0.1:" + port + " --password nope --duration 4 --script idle");
            var output = Finish(guest);
            Assert.Contains("\"joined\":false", output);
            Assert.Contains("\"rejected\":\"WrongPassword\"", output);
            Finish(host);
        }
    }
}
