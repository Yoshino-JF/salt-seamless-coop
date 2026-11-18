using System;
using System.Collections.Generic;
using System.Linq;

namespace SaltCoop.Core.Dev
{
    /// <summary>Map items come in kinds by what they are: keys and story items, runes, prayers and spells, gear, consumables.</summary>
    public enum FixtureKind { Door, Switch, Chest, KeyItem, RuneItem, MagicItem, GearItem, ConsumableItem, OtherItem, Trap, Sanctuary, Boss, Mimic }

    /// <summary>A place in the real world worth testing: a door, switch, chest, trap, sanctuary, boss or monster hiding as a chest.</summary>
    public sealed class Fixture
    {
        public readonly FixtureKind Kind;
        public readonly string Name;
        public readonly float X, Y;

        public Fixture(FixtureKind kind, string name, float x, float y)
        {
            Kind = kind;
            Name = name;
            X = x;
            Y = y;
        }
    }

    /// <summary>
    /// The test console's selection: one kind at a time, its fixtures in left-to-right order. Changing kind picks the
    /// fixture nearest the player; stepping wraps around.
    /// </summary>
    public sealed class FixtureCursor
    {
        private static readonly FixtureKind[] Order = (FixtureKind[])Enum.GetValues(typeof(FixtureKind));
        private readonly Dictionary<FixtureKind, Fixture[]> _byKind;

        public FixtureCursor(IEnumerable<Fixture> all)
        {
            var list = all.ToList();
            _byKind = Order.ToDictionary(k => k, k => list.Where(f => f.Kind == k).OrderBy(f => f.X).ThenBy(f => f.Y).ToArray());
        }

        public FixtureKind Kind { get; private set; } = FixtureKind.Door;

        public int Index { get; private set; }

        public int Count => _byKind[Kind].Length;

        public Fixture Current => Count == 0 ? null : _byKind[Kind][Index];

        public Fixture Step(int delta)
        {
            if (Count == 0) return null;
            Index = ((Index + delta) % Count + Count) % Count;
            return Current;
        }

        /// <summary>The next kind that has any fixture, at the fixture nearest (x, y).</summary>
        public void NextKind(float x, float y)
        {
            var at = Array.IndexOf(Order, Kind);
            for (var i = 1; i <= Order.Length; i++)
            {
                var kind = Order[(at + i) % Order.Length];
                if (_byKind[kind].Length == 0) continue;
                Kind = kind;
                Nearest(x, y);
                return;
            }
        }

        public void Nearest(float x, float y)
        {
            var list = _byKind[Kind];
            if (list.Length == 0) return;
            var best = 0;
            for (var i = 1; i < list.Length; i++)
            {
                if (Dist(list[i], x, y) < Dist(list[best], x, y)) best = i;
            }
            Index = best;
        }

        private static float Dist(Fixture f, float x, float y) => (f.X - x) * (f.X - x) + (f.Y - y) * (f.Y - y);
    }

    public static class DevProfiles
    {
        /// <summary>Test tools only run in the dev-* profiles and the smoke tests' profiles, never on a player's own saves.</summary>
        public static bool IsTestProfile(string name) =>
            name != null && (name.StartsWith("dev-", StringComparison.OrdinalIgnoreCase) || name.StartsWith("smoke-", StringComparison.OrdinalIgnoreCase));
    }
}
