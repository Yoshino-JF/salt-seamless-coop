using System;
using System.Security.Cryptography;
using System.Text;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.Session
{
    public sealed class SessionConfig
    {
        public const string CurrentVersion = "0.8.5";
        public static string RoomVersion => CurrentVersion + " / P" + PacketCodec.ProtocolVersion;
        public string ModVersion = CurrentVersion;
        public string GameFingerprint = "";
        public string Password = "";

        /// <summary>A guest that came into a friend's room without typing its number (phase 7A): the room's own hash,
        /// read from the room. Null: the hash of Password.</summary>
        public string PasswordHash;

        /// <summary>What a guest shows the host.</summary>
        public string HashToSend => PasswordHash ?? HashPassword(Password);
        public string Name = "player";
        public int MaxPlayers = 4;

        /// <summary>Running a test profile (dev-*, smoke-*): test tools are on, so only other test profiles may join.</summary>
        public bool TestMode;
        public double HeartbeatSeconds = 1;
        public double HelloRetrySeconds = 3;
        public double ClientTimeoutSeconds = 10;
        /// <summary>How long a guest waits for a silent host before it gives the session up (design 5.9: 30 s). The
        /// host's value reaches every guest in its Welcome and replaces the guest's own.</summary>
        public double HostTimeoutSeconds = 30;
        /// <summary>A host silent for this long is "away for a moment": the guest holds its game until it is back.</summary>
        public double HostSilentSeconds = 3;

        public static string HashPassword(string password)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes("saltcoop:" + (password ?? "")));
                var sb = new StringBuilder(hash.Length * 2);
                foreach (var b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// A guest's search for the room of a number. Rooms are found by number and mod version together, so a room of
    /// another version looked the same as no room at all. After a search that found nothing, the next one asks for
    /// the number alone: a room found that way is of another version, and the player is told so.
    /// </summary>
    public sealed class RoomSearch
    {
        // A Steam lobby can outlive its host and silently transfer ownership to a guest.
        public static bool SameHost(ulong actual, string advertised, ulong expected = 0) =>
            actual != 0 && ulong.TryParse(advertised, out var original) && actual == original
            && (expected == 0 || expected == actual);

        /// <summary>The search to make now leaves the version out.</summary>
        public bool AnyVersion { get; private set; }

        /// <summary>The search found no room: what to tell the player. The next search is of the other kind.</summary>
        public string NothingFound(string localVersion)
        {
            AnyVersion = !AnyVersion;
            return "没有找到房间（本机 MOD 版本 " + localVersion + "），请确认房主已开房、房间号一致";
        }

        /// <summary>The search found a room of this version (enter it; null) or of another (what to tell the player).</summary>
        public string Found(string roomVersion, string localVersion, out bool enter)
        {
            AnyVersion = false;
            enter = roomVersion == localVersion;
            if (enter) return null;
            if (string.IsNullOrEmpty(roomVersion)) return "找到的房间不是无缝联机 MOD 的房间";
            return "找到了房间，但 MOD 版本不同：房主是 " + roomVersion + "，本机是 " + localVersion + "。请两边换成同一个版本";
        }
    }

    public static class RejectText
    {
        public static string ToChinese(RejectReason reason)
        {
            switch (reason)
            {
                case RejectReason.ProtocolMismatch: return "联机协议版本不一致，请把 MOD 更新到相同版本";
                case RejectReason.ModVersionMismatch: return "MOD 版本和房主不一致，请更新到相同版本";
                case RejectReason.GameVersionMismatch: return "游戏版本和房主不一致，请把游戏更新到相同版本";
                case RejectReason.WrongPassword: return "房间密码错误";
                case RejectReason.RoomFull: return "房间已满";
                case RejectReason.WorldNotReady: return "房主还没进入世界，正在等待";
                case RejectReason.BossFightInProgress: return "房主正在打 Boss，打完后自动加入";
                case RejectReason.TestModeMismatch: return "测试档只能和测试档联机（dev-host 配 dev-join），正常存档只能和正常存档联机";
                default: throw new ArgumentOutOfRangeException(nameof(reason));
            }
        }
    }
}
