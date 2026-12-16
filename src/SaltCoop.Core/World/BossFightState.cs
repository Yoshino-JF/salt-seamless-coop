using System.Collections.Generic;
using System.Linq;
using SaltCoop.Core.Protocol;

namespace SaltCoop.Core.World
{
    public enum BossFightOutcome { None, Fighting, Won, Wiped }

    /// <summary>
    /// The host's view of one boss fight (design 5.4): who is in it, who has died. The fight is won when the boss dies and
    /// lost when nobody in it is left alive; a player who drops out has left it. Only the host keeps one; guests act on
    /// what the host announces.
    /// </summary>
    public sealed class BossFightState
    {
        private readonly List<byte> _alive = new List<byte>();
        private readonly List<byte> _dead = new List<byte>();
        private readonly Dictionary<byte, uint> _tickets = new Dictionary<byte, uint>();
        private uint _nextTicket;

        public bool TryRescue(BossRescue request, out BossRescue announcement)
        {
            announcement = default;
            if (!IsFighting || !request.Valid || !_dead.Contains(request.Target)) return false;
            if (request.Waiting)
            {
                if (request.Ticket != 0 || _tickets.ContainsKey(request.Target)) return false;
                _tickets.Add(request.Target, ++_nextTicket);
                announcement = new BossRescue(request.Target, MonsterState.NoPlayer, _nextTicket);
                return true;
            }
            if (!_alive.Contains(request.Caster) || !_tickets.TryGetValue(request.Target, out var ticket)
                || request.Ticket != ticket) return false;
            _tickets.Remove(request.Target);
            _dead.Remove(request.Target);
            _alive.Add(request.Target);
            announcement = request;
            return true;
        }

        public int Arena { get; private set; } = -1;
        public ushort BossNetId { get; private set; }
        public BossFightOutcome Outcome { get; private set; } = BossFightOutcome.None;
        public bool IsFighting => Outcome == BossFightOutcome.Fighting;
        public IReadOnlyList<byte> AliveIds => _alive;
        public IReadOnlyList<byte> DeadIds => _dead;

        public void Start(int arena, ushort bossNetId, IEnumerable<byte> players)
        {
            Clear();
            Arena = arena;
            BossNetId = bossNetId;
            _alive.AddRange(players.Distinct());
            Outcome = _alive.Count > 0 ? BossFightOutcome.Fighting : BossFightOutcome.Wiped;
        }

        public void PlayerDied(byte id)
        {
            if (!IsFighting || !_alive.Remove(id)) return;
            _dead.Add(id);
            if (_alive.Count == 0) Outcome = BossFightOutcome.Wiped;
        }

        public void PlayerLeft(byte id)
        {
            _tickets.Remove(id);
            if (!IsFighting) return;
            _alive.Remove(id);
            _dead.Remove(id);
            if (_alive.Count == 0) Outcome = BossFightOutcome.Wiped;
        }

        public void BossDied()
        {
            if (IsFighting) Outcome = BossFightOutcome.Won;
        }

        public void Clear()
        {
            _tickets.Clear();
            _alive.Clear();
            _dead.Clear();
            Arena = -1;
            BossNetId = 0;
            Outcome = BossFightOutcome.None;
        }
    }
}

namespace SaltCoop.Core.World
{
    /// <summary>
    /// A boss is tougher with more players (design 5.4: +70% health per extra player, damage unchanged). The game's max
    /// health cannot be changed safely (its method returns a float, which this runtime cannot patch), so the host takes
    /// a smaller share of each blow instead: the same number of blows kills it, and its bar drains in proportion.
    /// </summary>
    public static class BossToughness
    {
        public const int DefaultBonusPercent = 70;

        public static float Multiplier(int players, int bonusPercent) => 1f + System.Math.Max(0, players - 1) * bonusPercent / 100f;

        /// <summary>The boss's health after a change, softened: damage divided by the multiplier; healing and kills left as they are.</summary>
        public static float Soften(float before, float after, float multiplier)
        {
            if (after >= before || after <= 0f || multiplier <= 1f) return after;
            return before - (before - after) / multiplier;
        }
    }
}

namespace SaltCoop.Core.World
{
    /// <summary>
    /// Whom a player who died in a boss fight watches: the same teammate while they live; when they die, the next living
    /// one after them by player number (round to the first); a step left or right moves round the living.
    /// </summary>
    public static class SpectateOrder
    {
        /// <param name="living">Living teammates' player numbers, in order.</param>
        /// <param name="current">The one watched until now, if any.</param>
        /// <param name="step">-1, 0 or 1: the player asked for the one before or after.</param>
        public static byte? Next(IReadOnlyList<byte> living, byte? current, int step)
        {
            if (living == null || living.Count == 0) return null;
            var i = current.HasValue ? IndexOf(living, current.Value) : -1;
            if (i < 0)
            {
                // Nobody yet, or the watched one died: the next one after them.
                for (i = 0; i < living.Count && current.HasValue && living[i] < current.Value; i++) { }
                return living[i < living.Count ? i : 0];
            }
            if (step == 0) return living[i];
            return living[((i + System.Math.Sign(step)) % living.Count + living.Count) % living.Count];
        }

        private static int IndexOf(IReadOnlyList<byte> list, byte value)
        {
            for (var i = 0; i < list.Count; i++) if (list[i] == value) return i;
            return -1;
        }
    }
}
