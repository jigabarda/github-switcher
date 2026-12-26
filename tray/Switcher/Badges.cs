using System;
using System.Collections.Generic;
using System.Linq;

namespace Switcher
{
    internal sealed record Badge(string Letter, string Color)
    {
        /// <summary>The profile picture as a PNG. The letter is shown without one.</summary>
        public byte[]? Picture { get; init; }
    }

    /// <summary>Gives each account a letter and a color. Earlier accounts keep theirs when more are added.</summary>
    internal static class Badges
    {
        public static readonly string[] Colors = { "#4CA6FF", "#FFC278", "#8FDDB0", "#F2A6CE" };
        public const string Ink = "#101820";

        public static Dictionary<string, Badge> Assign(IEnumerable<string> logins)
        {
            var result = new Dictionary<string, Badge>(StringComparer.OrdinalIgnoreCase);
            foreach (var login in logins)
            {
                if (!result.ContainsKey(login))
                {
                    result[login] = new Badge(Letter(login, result), Colors[result.Count % Colors.Length]);
                }
            }
            return result;
        }

        // The initial, or the first letter that sets this login apart from the account already using it.
        private static string Letter(string login, Dictionary<string, Badge> taken)
        {
            var upper = login.ToUpperInvariant();
            var used = new HashSet<string>(taken.Values.Select(badge => badge.Letter));
            var initial = upper.Substring(0, 1);
            if (!used.Contains(initial))
            {
                return initial;
            }
            var other = taken.First(pair => pair.Value.Letter == initial).Key.ToUpperInvariant();
            var same = 0;
            while (same < upper.Length && same < other.Length && upper[same] == other[same])
            {
                same++;
            }
            return upper.Substring(same).Concat(upper)
                .Where(char.IsLetterOrDigit)
                .Select(c => c.ToString())
                .FirstOrDefault(c => !used.Contains(c)) ?? initial;
        }

        /// <summary>Known accounts in the order first seen, followed by new ones.</summary>
        public static List<string> Order(IEnumerable<string> remembered, IEnumerable<string> current)
        {
            var now = current.ToList();
            return remembered.Concat(now.OrderBy(login => login, StringComparer.OrdinalIgnoreCase))
                .Where(login => now.Contains(login, StringComparer.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
