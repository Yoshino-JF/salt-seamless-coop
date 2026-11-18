using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.Session
{
    public enum JoinKind { FriendRoom, Remembered, TypeCode, Loopback }

    /// <summary>A Steam friend who has a room open, and the mod version that room runs.</summary>
    public sealed class FriendRoom
    {
        public readonly ulong Lobby;
        public readonly string Name;
        public readonly string Version;

        public FriendRoom(ulong lobby, string name, string version)
        {
            Lobby = lobby;
            Name = name ?? "";
            Version = version ?? "";
        }
    }

    public sealed class JoinEntry
    {
        public readonly JoinKind Kind;
        public readonly string Text;
        public readonly bool Enabled;
        public readonly ulong Lobby;

        public JoinEntry(JoinKind kind, string text, bool enabled = true, ulong lobby = 0)
        {
            Kind = kind;
            Text = text;
            Enabled = enabled;
            Lobby = lobby;
        }
    }

    /// <summary>
    /// The lines of the menu's "join a room" page (phase 7A): the friends' rooms first (one of another mod version is
    /// shown, so the player sees why it cannot be entered), then the number used last time, then typing a number. On
    /// the test link there is only the room on this machine.
    /// </summary>
    public static class JoinList
    {
        private const string RoomOf = " \u7684\u623f\u95f4";
        private const string OtherVersion = "\uff08\u7248\u672c\u4e0d\u540c\uff1a";
        private const string LastRoom = "\u4e0a\u6b21\u7684\u623f\u95f4\uff08";
        private const string Close = "\uff09";
        private const string TypeCode = "\u8f93\u5165\u623f\u95f4\u53f7";
        private const string LocalRoom = "\u672c\u673a\u623f\u95f4 ";

        /// <param name="english">The game runs in a language other than Chinese: the lines are English.</param>
        public static JoinEntry[] Build(IEnumerable<FriendRoom> rooms, string localVersion, string remembered, string loopback, bool english = false)
        {
            if (loopback != null) return new[] { new JoinEntry(JoinKind.Loopback, (english ? "Local room " : LocalRoom) + loopback) };

            var list = new List<JoinEntry>();
            var all = (rooms ?? Enumerable.Empty<FriendRoom>()).OrderBy(r => r.Name, System.StringComparer.Ordinal).ToArray();
            foreach (var r in all.Where(r => r.Version == localVersion))
                list.Add(new JoinEntry(JoinKind.FriendRoom, r.Name + (english ? "'s room" : RoomOf), true, r.Lobby));
            foreach (var r in all.Where(r => r.Version != localVersion))
                list.Add(new JoinEntry(JoinKind.FriendRoom, english ? r.Name + "'s room (version " + r.Version + ")" : r.Name + RoomOf + OtherVersion + r.Version + Close, false, r.Lobby));
            if (!string.IsNullOrEmpty(remembered))
                list.Add(new JoinEntry(JoinKind.Remembered, english ? "Last room (" + remembered + ")" : LastRoom + remembered + Close));
            list.Add(new JoinEntry(JoinKind.TypeCode, english ? "Enter room number" : TypeCode));
            return list.ToArray();
        }
    }
}
